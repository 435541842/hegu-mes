namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class LaunchAcceptance(NpgsqlDataSource source,bool demo)
{
    internal static string Version => MesRelease.Version;

    public static async Task<bool> Online(NpgsqlDataSource pool,CancellationToken ct)
    {
        await using var cmd=pool.CreateCommand("""
            select exists(select 1 from worker_pulse where version=@version
                and seen between clock_timestamp()-interval '60 seconds' and clock_timestamp())
            """);
        cmd.Parameters.AddWithValue("version",Version);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public static async Task Pulse(NpgsqlDataSource pool,CancellationToken stop)
    {
        await using var cmd=pool.CreateCommand("""
            insert into worker_pulse(id,version,seen) values(true,@version,clock_timestamp())
            on conflict(id) do update set seen=clock_timestamp(),version=excluded.version
            """);
        cmd.Parameters.AddWithValue("version",Version);
        await cmd.ExecuteNonQueryAsync(stop);
    }

    async Task<JsonObject> Facts(Db db)
    {
        return await db.Get($"""
            select clock_timestamp() checked,(select site from group_identity) factory,
              (select max(version) from schema_migrations) migration,
              (select seen from worker_pulse) pulse,
              exists(select 1 from worker_pulse where version=@version and seen between clock_timestamp()-interval '60 seconds' and clock_timestamp()) worker,
              (select count(*)>=2 and count(*) filter(where r.sync_state in ('sync','quorum'))>=1
                 from pg_stat_replication r where state='streaming' and application_name<>'pg_basebackup'
                 and not exists(select 1 from pg_replication_slots s where s.active_pid=r.pid and s.slot_type='logical')) replicas,
              not pg_is_in_recovery() and current_setting('transaction_read_only')='off' writable,
              {CutoverFacts.Columns}, {LaunchSignals.Columns}
            """,new{version=Version,demo});
    }

    static LaunchHealth Health(JsonObject facts) => new(
        facts.Int("migration") == SchemaMigration.Latest, facts["writable"]!.GetValue<bool>(),
        facts["worker"]!.GetValue<bool>(), facts["replicas"]!.GetValue<bool>(),
        facts.Num("grants") > 0, facts.Num("recalls") > 0, facts.Num("issues") > 0,
        facts.Num("labels") > 0, facts.Num("mismatches") > 0,
        facts.Num("frozen") > 0, facts.Num("paused") > 0,
        facts.Num("downtime") > 0, facts.Num("urgent") > 0);

    public async Task<object> Run(Staff user,LaunchRequest? input,CancellationToken ct,long before=0)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        if(before<0)throw new Rule("请核对记录游标");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn, ct);
        if(input!=null)await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()::text,4028))");
        if(!await user.Valid(db,demo,input!=null))throw AccessProfile.Denied();
        var args=new{release=Version,demo,before};
        var state=await db.Get("""
            with scope as (
                select seq,(snapshot->>'pilotLine')::int line from launch_history
                where release=@release and rehearsal=@demo and item='试点产线' order by seq desc limit 1
            ), recent as (
                select distinct on(item) item,decision,actor,created,evidence,seq,owner,due,hours,
                    due>statement_timestamp() and ((@demo and owner='admin') or exists(
                        select from users where login=launch_history.owner and enabled and role_key='admin')) assigned,
                    due<=statement_timestamp() and decision in ('整改','提交复验','复验退回') late,
                    created between statement_timestamp()-interval '24 hours' and statement_timestamp() fresh
                from launch_history where release=@release and rehearsal=@demo
                    and seq>coalesce((select seq from scope),0) order by item,seq desc
            )
            select coalesce((select line from scope),0) line,
                (select h.snapshot->'rollout' from recent r join launch_history h using(seq)
                    where r.item='灰度投产' and r.seq>(select seq from recent
                        where item='单线试点' and decision='签核')) rollout,
                (select h.snapshot->'assessment'->>'token' from recent r join launch_history h using(seq)
                    where r.item='扩线准入') assessed,
                (select h.snapshot->'trial' from recent r join launch_history h using(seq)
                    where r.item='试点运行复盘' and r.seq>(select seq from recent
                        where item='单线试点' and decision='签核')) reviewed_trial,
                coalesce((select max(seq) from recent),(select seq from scope),0) revision,
                (select to_jsonb(h) from (
                    select seq,item,actor,evidence,created,snapshot from launch_history
                    where release=@release and rehearsal=@demo and item in ('整体验收','单线试点','扩线准入') and decision='签核'
                    order by seq desc limit 1) h) report,
                coalesce((select jsonb_agg(r order by seq desc) from recent r
                    where item<>'灰度投产' and (item<>'试点运行复盘' or seq>(select seq from recent where item='单线试点' and decision='签核'))),'[]') entries,
                coalesce((select jsonb_agg(h order by seq desc) from (
                    select seq,item,decision,actor,evidence,created,snapshot,owner,due,hours from launch_history
                    where release=@release and rehearsal=@demo and (@before=0 or seq<@before)
                    order by seq desc limit 21) h),'[]') history
            """,args);
        var entries=state["entries"]!.AsArray().Select(e=>new LaunchEntry(
            e!["item"]!.ToString(),e["decision"]!.ToString(),e["actor"]!.ToString(),e["fresh"]!.GetValue<bool>(),e.AsObject().Str("owner"),e["assigned"]?.GetValue<bool>()==true)).ToArray();
        var revision=(long)state.Num("revision");
        var complete=LaunchReview.Complete(entries);
        var signed=entries.Any(e=>e.Item==LaunchReview.Full && e.Decision=="签核");
        var pilotSigned=entries.Any(e=>e.Item==LaunchReview.Pilot && e.Decision=="签核");
        var reviewed=entries.Any(e=>e.Item==LaunchReview.Result && e.Fresh);
        var missing=LaunchReview.Missing(entries);
        var selecting=input?.Item==LaunchReview.Scope;
        var line=selecting?input!.Line:(int)state.Num("line");
        var facts=await Facts(db);
        var blockers=CutoverFacts.Evaluate(facts,line,Health(facts).Blockers(demo),demo);
        facts["limit"]=PilotRun.Limit;
        if(PilotRun.Limit>0 && line!=0 && line!=PilotRun.Limit)
            blockers=[..blockers,"验收范围与节点试点配置不一致"];
        var clear=blockers.Length==0 && line>0;
        var batch=input?.Batch?.Trim()??"";
        var reviewing=input?.Item==LaunchReview.Result;
        var previous=state["reviewed_trial"];
        var pilotSeq=state["entries"]!.AsArray().FirstOrDefault(e=>
            e!.AsObject().Str("item")==LaunchReview.Pilot && e.AsObject().Str("decision")=="签核");
        var held=previous?["batch"]?["code"]?.ToString()??"";
        if(pilotSeq!=null)
        {
            var trial=await PilotRun.Read(db,line,(long)pilotSeq.AsObject().Num("seq"),held);
            facts["trial"]=trial;
            if(!demo)reviewed=reviewed && trial.Flag("eligible") && JsonNode.DeepEquals(previous,trial);
        }
        var ready=signed && pilotSigned && reviewed && complete && clear;
        var issue=entries.FirstOrDefault(e=>e.Item==ExpansionReview.Issue);
        var unresolved=ExpansionReview.Open(issue?.Decision);
        var log=state["entries"]!.AsArray().Select(x=>x!.AsObject()).ToArray();
        long Sequence(string key) => (long)(log.FirstOrDefault(e=>e.Str("item")==key)?.Num("seq")??0);
        // A new full sign-off or incident cancels every earlier admission, including pending requests.
        var latest=Sequence(ExpansionReview.Item)>Math.Max(Sequence(LaunchReview.Full),Sequence(ExpansionReview.Issue))
            ? entries.FirstOrDefault(e=>e.Item==ExpansionReview.Item) : null;
        var assessment=pilotSeq==null ? null : await PilotShifts.Read(db,line,(long)pilotSeq.AsObject().Num("seq"));
        var token=assessment?.Str("token")??"";
        var unchanged=token!="" && token==state.Str("assessed");
        var qualified=ready && !unresolved && (demo || (PilotRun.Limit==line && assessment?.Flag("eligible")==true));
        facts["assessment"]=assessment;
        facts["fullSeq"]=Sequence(LaunchReview.Full);
        var credential=pilotSigned ? await PilotRun.CurrentAdmission(db,Sequence(LaunchReview.Pilot),demo) : 0;
        var permit=qualified && unchanged && latest is {Decision:"签核",Fresh:true}
            ? credential : 0;
        var expansion=new {status=latest?.Decision??"", fresh=latest?.Fresh==true,
            unchanged,qualified,unresolved,admitted=!demo && permit>0};
        var plan=state["rollout"]?.Deserialize<RolloutPlan>(ProgressiveRollout.Web)??RolloutPlan.Empty;
        var rollout=new ProgressiveRollout(plan.AtCredential(credential),pilotSigned ? Sequence(LaunchReview.Pilot) : 0,
            line,permit,demo);
        if(input==null){
            var admins=await db.Get("""
                select array(select login from users where role_key='admin' and enabled
                    union select 'admin' where @demo order by 1) names
                """,new{demo});
            var history=state["history"]!.AsArray();
            var more=history.Count>20;
            if(more)history.RemoveAt(20);
            return new{release=Version,demo,revision,admins=admins["names"],report=state["report"],entries=state["entries"],history,more,complete,signed,
                line,pilotSigned,reviewed,missing,deferrable=LaunchReview.Deferrable,
                pilotReady=!demo && pilotSigned && missing.Length==0 && clear,
                ready=!demo && ready,expansion,rollout=await rollout.View(db),items=LaunchReview.Items,facts,blockers};
        }
        // Persist only the selected line. A report must not depend on later configuration changes.
        if(input.Item!=RolloutPlan.Item)facts.Remove("lines");
        var actor=user.Login;
        var evidence=input.Evidence?.Trim()??"";
        if(input.Id==Guid.Empty || evidence.Length is <4 or >300 || evidence.Any(char.IsControl))
            throw new Rule("请提供有效操作号和 4 至 300 字的证据编号或说明");
        var owner=input.Owner?.Trim()??"";
        var assign=input.Decision=="整改";
        if(assign ? (owner.Length==0 || input.Hours is <1 or >720) : (owner.Length!=0 || input.Hours!=0))
            throw new Rule("整改须指定本厂管理员及 1 至 720 小时的期限，其他操作不可改派");
        if(selecting ? input.Line<=0 : input.Line!=0)throw new Rule("请在试点产线登记时指定一条有效产线");
        if(!reviewing && batch!="")throw new Rule("仅试点复盘可指定成品批号");
        var admission=input.Item==ExpansionReview.Item;
        var incident=input.Item==ExpansionReview.Issue;
        var assessmentId=input.Assessment??"";
        if((!admission || input.Decision=="撤回") && assessmentId!="")throw new Rule("仅扩线核账或签核可指定班次凭据");
        var command=ProgressiveRollout.Validate(input);
        var values=new{command,batch,assessmentId,input.Line,input.Id,input.Item,input.Decision,actor,evidence,input.Revision,release=Version,demo,owner,input.Hours};
        var old=await db.One("""
            select seq,actor=@actor and item=@item and decision=@decision and previous=@revision and
                rehearsal=@demo and release=@release and evidence=@evidence and
                (item<>'灰度投产' or snapshot->'command'=nullif(@command,'')::jsonb) and
                (item<>'扩线准入' or decision='撤回' or snapshot->'assessment'->>'token'=@assessmentId) and
                (item<>'试点运行复盘' or coalesce(snapshot->>'reviewBatch','')=@batch) and
                (@line=0 or (snapshot->>'pilotLine')::int=@line) and
                (decision<>'整改' or (owner=@owner and hours=@hours)) same from launch_history where operation=@id
            """,values);
        if(old!=null){
            if(old["same"]?.GetValue<bool>()!=true)throw new Rule("操作号已使用",409);
            return new{revision=(long)old.Num("seq")};
        }
        if(revision!=input.Revision)throw new Rule("验收记录已更新，请刷新后重新确认",409);
        if(selecting && PilotRun.Limit>0 && line!=PilotRun.Limit)throw new Rule("请选择部署配置指定的试点线",409);
        if(selecting && (facts["scope"]==null || line==(int)state.Num("line")))throw new Rule("请选择不同且存在的试点产线");
        if(line==0)throw new Rule("请先登记试点产线",409);
        if(input.Item==RolloutPlan.Item)
        {
            var saved=await rollout.Save(db,input,facts,actor,evidence);
            await tx.CommitAsync(ct);
            return new{revision=saved};
        }
        if(admission)
        {
            if(input.Decision!="撤回" && (token=="" || assessmentId!=token))
                throw new Rule("班次核账数据已变化，请刷新",409);
            ExpansionReview.Check(latest,input.Decision,actor,issue?.Owner??"",qualified,unchanged);
        }
        else if(incident) ExpansionReview.Correct(issue,input.Decision,actor,pilotSigned);
        else
        {
            if(input.Item==LaunchReview.Full && input.Decision=="签核" && unresolved)
                throw new Rule("须先办结试运行异常",409);
            LaunchReview.Check(input.Item,input.Decision,actor,entries,signed,!clear,pilotSigned);
        }
        if(reviewing)
        {
            var trial=facts["trial"]!.AsObject();
            if(!demo && (!clear || missing.Length>0 || !trial.Flag("eligible")))
                throw new Rule("试点批次尚未完成或存在阻断，请核对投料、报工、终检和放行",409);
            if((!demo || batch!="") && batch!=trial["batch"]?["code"]?.ToString())
                throw new Rule("复盘批次已变化，请刷新后核对",409);
            facts["reviewBatch"]=batch;
        }
        if(input.Item==LaunchReview.Full && input.Decision=="签核" && !reviewed)
            throw new Rule("请重新核对试点批次并完成复盘",409);
        if(pilotSigned && assign && !incident)
            throw new Rule("试点已签核，新增或改派整改须先撤回试点签核",409);
        if(assign && !(demo && owner=="admin") && !await db.Exists(
            "select 1 from users where login=@owner and role_key='admin' and enabled for share",new{owner}))
            throw new Rule("责任人须为本厂启用的管理员");
        if(input.Decision=="签核")
        {
            facts["stage"]=input.Item;
            facts["pilotSeq"]=pilotSeq?["seq"]?.DeepClone();
            var proofs=state["entries"]!.AsArray().Where(e=>e!.AsObject().Str("item") is not (LaunchReview.Full or LaunchReview.Pilot)
                && (admission || e.AsObject().Str("item")!=ExpansionReview.Item))
                .Select(e=>e!.DeepClone()).ToArray();
            facts["proofs"]=new JsonArray(proofs);
            var fixes=await db.Get("""
                with accepted as (
                  select distinct on(item) item,seq,owner from launch_history
                  where release=@release and rehearsal=@demo and item<>'整体验收'
                  and seq>coalesce((select max(seq) from launch_history where release=@release and rehearsal=@demo and item='试点产线'),0)
                  order by item,seq desc
                )
                select coalesce(jsonb_agg(d order by d.seq),'[]') actions from accepted a
                cross join lateral (
                    select seq,item,decision,actor,created,evidence,owner,due from launch_history h
                    where release=@release and rehearsal=@demo and h.item=a.item and h.seq<a.seq and h.seq>coalesce((select max(seq) from launch_history
                        where release=@release and rehearsal=@demo and item='试点产线'),0)
                    order by h.seq desc limit 2
                ) d where a.owner<>''
                """,args);
            facts["corrections"]=fixes["actions"]!.DeepClone();
        }
        var next=await db.Scalar("""
            with prior as (
                select owner,due,hours from launch_history where item=@item and release=@release and rehearsal=@demo
                and decision in ('整改','提交复验','复验退回','通过') order by seq desc limit 1
            )
            insert into launch_history(operation,item,decision,actor,evidence,previous,release,rehearsal,snapshot,owner,due,hours)
            select @id,@item,@decision,@actor,@evidence,@revision,@release,@demo,@snapshot::jsonb,
              case when @assign then @owner when @carry then p.owner else '' end,
              case when @assign then clock_timestamp()+make_interval(hours=>@hours) when @carry then p.due end,
              case when @assign then @hours when @carry then p.hours else 0 end
            from (select 1) x left join prior p on true returning seq
            """,new{input.Id,input.Item,input.Decision,actor,evidence,input.Revision,release=Version,demo,
                owner,input.Hours,assign,carry=entries.Any(e=>e.Item==input.Item && e.Decision is "整改" or "提交复验" or "复验退回"),
                snapshot=facts.ToJsonString()});
        await tx.CommitAsync(ct);
        return new{revision=long.Parse(next)};
    }
}
