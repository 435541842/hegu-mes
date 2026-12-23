namespace Hegu.MES.Infrastructure;

using Npgsql;
using IsolationLevel = System.Data.IsolationLevel;
using System.Text.Json.Nodes;

sealed class MessageInbox(NpgsqlDataSource source, bool demo)
{
    // Build all sources from a single snapshot, including the current actor's grants.
    static async Task<object> Scope(Db db, Staff user, bool demo, bool onsite, bool write,
        string category="",string filter="",string q="",int page=0,string[]? tokens=null)
    {
        if (!await user.Valid(db,demo,write)) throw AccessProfile.Denied();
        var profile = user.Role=="custom" ? await ScopedAccess.Load(db,user) : null;
        var now = DateTimeOffset.UtcNow;
        bool Visible(string menu) => WorkspaceMenu.Visible(menu,user.Role,profile,now);
        bool May(string menu,string action,bool standard) => profile==null ? standard :
            profile.Roles.Any(r=>r.Menus.Contains(menu) && r.Actions.Contains(action) && (r.Until==null || r.Until>now));
        var eligible = Visible("workflow") ? await Workflow.AssignedKinds(db,demo,user.Login) : Array.Empty<string>();
        return new {
            demo,user.Login, user.Role, user.Version,forms=Visible("extensions"),
            templates=profile?.Roles.Where(r=>r.Menus.Contains("extensions") && (r.Until==null || r.Until>now))
                .Select(r=>r.Template).ToArray()??[user.Role], simulated=user.IsDemo, eligible, audience=DeskService.Audience(user,profile),
            category, filter, q=q.Trim(), skip=page*20, tokens=tokens??Array.Empty<string>(),
            ebrQuality=May("ebr","ebrReview",user.Role is "qc" or "admin"),
            ebrFinal=May("ebr","ebrArchive",user.Role is "leader" or "admin"),
            sopReview=May("sop","sopReview",user.Role is "leader" or "qc" or "admin"),
            sopFirst=May("sop","sopFirst",user.Role is "leader" or "qc" or "admin"),
            equipment=Visible("equipment"),andon=Visible("andon") || profile==null,
            lineLead=profile is { Emergency:true,Supervisor:true } &&
                (May("feed","lineStop",false) || May("feed","lineResume",false)),
            stopLines=profile?.Lines??Array.Empty<int>(),
            stopQc=May("stock","freeze",user.Role is "admin" or "qc"),
            stopFeed=May("feed","feed",user.Role is "admin" or "leader" or "operator" or "worker") ||
                (profile is { Emergency:true,Supervisor:true } && May("feed","reconcile",false)),
            zones=profile?.Zones ?? ["原料库","包材库","冷库"], unrestricted=profile==null,
            stock=Visible("stock"), workflow=Visible("workflow"),
            master=Visible("mdm"),masterReview=May("mdm","mdmReview",user.Role is "admin" or "leader"),
            approve=May("purchase","poApprove",user.Role is "leader" or "admin"),
            receive=onsite && May("purchase","poReceive",user.Role is "warehouse" or "admin"),
            imports=onsite && May("transfers","importTask",user.Role=="admin"),
            exports=May("transfers","exportTask",user.Role is "warehouse" or "admin" or "leader" or "viewer" or "qc")
        };
    }

    // A new document revision, escalation or retry must not inherit an old read receipt.
    const string Sources = """
        with inventory as materialized (
            select l.code,l.zone,l.material,l.expires,l.revision,l.frozen,upstream_frozen(l.code) upstream,p.critical
            from lots l cross join stock_policy p where @stock and (@unrestricted or l.zone=any(@zones))
              and (l.qty>0 or exists(select 1 from allocations a where a.lot=l.code and a.qty>0))
        ), messages(category,code,title,detail,urgent,due,version) as (
            select 'ebr',s.batch,'电子批记录 · '||s.state,s.batch||' · V'||s.version||' · '||s.author,
              false,s.updated,s.version||'/'||s.step
            from ebr_status s join batches b on b.code=s.batch join orders o on o.code=b.wo
            where ((@ebrQuality and s.state='待质审') or (@ebrFinal and s.state='待终审' and s.reviewer<>@login))
              and s.author<>@login and (@unrestricted or o.line=any(@stopLines))
            union all
            select 'sop','doc/'||d.id,'指导书待审 · '||d.title,d.station||' · '||d.product||' · V'||d.version,
              false,d.created,d.revision::text
            from sop_library d where @sopReview and d.author<>@login and d.status='待审'
              and (@unrestricted or d.line=any(@stopLines))
            union all
            select 'sop','first/'||r.doc||'/'||r.batch||'/'||r.device||'/'||r.subject,
              '首件待复核 · '||d.title,r.batch||' · '||r.device||' · '||r.subject,true,r.updated,r.revision::text
            from sop_runs r join sop_docs d on d.id=r.doc join batches b on b.code=r.batch
            where @sopFirst and r.subject<>@login and r.state='待首件' and b.state='生产中'
              and (@unrestricted or d.line=any(@stopLines))
            union all
            select 'eam','job/'||j.ticket,coalesce(x.priority,'普通')||'维修 · '||m.name,
              j.ticket||' · '||j.status||coalesce(' · '||j.assignee,''),coalesce(x.priority='紧急',false),
              j.created,j.revision::text
            from repair_jobs j join machines m on m.code=j.machine left join eam_jobs x using(ticket)
            where j.status<>'已验收' and @equipment and (@unrestricted or m.line=any(@stopLines))
            union all
            select 'eam','plan/'||m.code,'维保到期 · '||m.name,
              concat_ws(' · ',m.code,case when m.inspect_due<=current_date then '点检' end,
                case when m.maintain_due<=current_date then '保养' end),
              least(m.inspect_due,m.maintain_due)<current_date,least(m.inspect_due,m.maintain_due)::timestamptz,
              concat_ws('/',m.inspect_due,m.maintain_due,m.inspect_due<=current_date,m.maintain_due<=current_date)
            from machines m where @equipment and m.enabled and least(m.inspect_due,m.maintain_due)<=current_date
              and (@unrestricted or m.line=any(@stopLines))
            union all
            select 'andon',a.id::text,'安灯呼叫 · '||l.name||' · '||a.station,
              a.kind||' · '||a.state||case when a.state='待响应' and a.due<=now() then ' · 已超时'
                when a.owner=@login then ' · 我负责' else '' end,
              a.state='待响应' or a.owner=@login or a.caller=@login,
              case when a.state='待响应' then a.due end,a.revision||'/'||(a.state='待响应' and a.due<=now())
            from andon_calls a join lines l on l.id=a.line
            where a.closed is null and @andon and (@unrestricted or a.line=any(@stopLines))
            union all
            select 'linecase',c.id::text,'产线停线 · '||l.name,
              c.cause||' · '||case when c.applicant is null then '整改中' else '待独立复产审批' end
              ||case when c.due<=now() then ' · 已超时' else '' end,true,c.due,c.revision||'/'||(c.due<=now())
            from line_cases c join lines l on l.id=c.line where c.resumed is null
              and (@lineLead or @stopFeed or @stopQc or @role='warehouse') and (@unrestricted or c.line=any(@stopLines))
            union all
            select 'freeze',s.id::text,'现场冻结 · '||s.lot,
              case when s.pending>0 then (case when s.escalated then '超时 · ' else '' end)||s.pending||' 项待停投签收'
                   when s.unsettled>0 then '待主管核账' when s.applicant is null then '待申请解冻' else '待独立复核' end,
              true,s.due,s.revision||'/'||s.escalated||'/'||s.unsettled
            from stop_progress s join lots l on l.code=s.lot where s.released is null
              and (@unrestricted or l.zone=any(@zones)) and (@stopQc or (@stopFeed and exists(
                select from stop_tasks t join lots m on m.code=t.material_lot where t.ticket=s.id
                and (@unrestricted or (t.line=any(@stopLines) and m.zone=any(@zones))))))
            union all
            select 'operations',n.alert::text,'灰度预警 · '||a.title,
              case n.stage when 0 then '首报' when 1 then '一级升级' else '二级升级' end ||
              case when n.fallback then '（责任账号不可用）' else '' end || ' · ' || e.detail,
              a.active and a.severity='严重' and notice_event_live(a,n.event),n.created,n.id::text
            from rollout_notices n join ops_alerts a on a.id=n.alert
              join ops_alert_events e on e.alert=n.alert and e.revision=n.event
            where n.recipient=@login and n.stamp=@version and a.rehearsal=@demo
              and @role='admin' and n.created>=now()-interval '30 days'
            union all
            select 'operations',n.alert::text,'运维告警 · '||a.title,n.body,a.active and a.severity='严重' and a.state<>'已关闭',
              n.updated,n.id::text from notify_queue n join ops_alerts a on a.id=n.alert
              where n.channel='站内信' and n.state='已受理' and n.target='@'||@login and n.stamp=@version
                and n.rehearsal=@demo and @role='admin' and n.updated>=now()-interval '30 days'
            union all
            select 'mdm',r.id::text,'主数据待审核 · '||(r.entries->0->>'code'),
              r.actor||' 提交'||r.operation||' · '||jsonb_array_length(r.entries)||' 条',false,r.created,'review'
            from mdm_requests r where @master and @masterReview and r.actor<>@login
              and not exists(select 1 from mdm_decisions d where d.id=r.id)
            union all
            select 'mdm',r.id::text,'主数据'||(case when d.approved then '已批准' else '已驳回' end)||' · '||(r.entries->0->>'code'),
              d.actor||' 复核 · '||jsonb_array_length(r.entries)||' 条',false,d.decided,'result'
            from mdm_requests r join mdm_decisions d using(id)
            where @master and r.actor=@login and d.decided>=now()-interval '30 days'
            union all
            select 'automation',case when n.urgent or r.number is null then r.code else (p.spec->>'form')||'/'||r.number end,
                   '自动化 · '||(p.spec->>'name'),n.body,n.urgent,n.created,n.run::text||':'||n.step
            from auto_notices n join auto_runs r on r.id=n.run join auto_plans p on p.code=r.code and p.version=r.version
            where n.recipient=@login and n.actor_version=@version and n.created>=now()-interval '30 days'
              and (not n.urgent or r.state='失败') and (@role='admin' or
                (@forms and not n.urgent and r.number is not null and exists (
                    select 1 from ext_forms f join ext_versions v on v.code=f.code and v.version=f.current_version
                    where f.enabled and f.code=p.spec->>'form' and jsonb_exists_any(v.definition->'roles',@templates))))
            union all
            select 'workflow',c.ticket,c.kind||'审批 · '||c.title,'发起人 '||c.requester,
                   c.due<=now(),c.due,c.revision::text
            from wf_tasks t join wf_cases c on c.ticket=t.ticket and c.step=t.step
            where t.assignee=@login and not t.voted and c.status='待审批' and c.kind=any(@eligible)
            union all
            select 'result',c.ticket,c.kind||' · '||c.status,c.title,
                   false,c.changed,c.revision::text
            from wf_cases c where @workflow and c.requester=@login and c.status in ('已批准','已驳回')
              and c.changed>=now()-interval '30 days'
            union all
            select 'purchase',o.code,case when o.status='待审批' then '采购待审批' else '采购待收货' end||' · '||o.material,
                   o.zone||' · '||o.status,o.due<current_date,o.due::timestamptz,o.revision::text
            from purchase_orders o where o.zone=any(@zones) and
              ((@approve and o.status='待审批' and o.requester<>@login and not exists
                (select 1 from wf_cases w where w.kind='采购' and w.reference=o.code))
                or (@receive and o.status in ('已批准','部分到货')))
            union all
            select 'stock',i.code,
                   case when i.frozen then '已冻结' when i.upstream then '上游冻结'
                        when i.expires<current_date then '已过期' else '临期提醒' end||' · '||i.material,
                   i.zone||' · 有效期至 '||i.expires::text,
                   i.frozen or i.upstream or i.expires<=current_date+i.critical,i.expires::timestamptz,
                   i.revision::text||':'||i.upstream::text
            from inventory i where i.frozen or i.upstream or i.expires<=current_date+(select warning from stock_policy)
            union all
            select 'analytics',s.id::text,'订阅报表 · '||(s.snapshot->'design'->>'name'),
                   (s.snapshot#>>'{design,query,from}')||' 至 '||(s.snapshot#>>'{design,query,to}'),
                   false,s.sent,s.id::text
            from report_deliveries s join report_designs d on d.id=s.report
            where d.login=@login and d.simulated=@simulated and s.audience=@audience and s.sent>=now()-interval '30 days'
            union all
            select 'transfers',id::text,kind||' · '||status,stage||' · '||format,
                   status in ('失败','有错误'),updated,attempt::text||':'||status
            from transfers where actor=@login and role_key=@role and not expired
              and ((@imports and kind='业务导入') or (@exports and kind<>'业务导入'))
              and status in ('待确认','失败','有错误','已完成')
        ), visible as (
            -- The delivery belongs to an account revision. Urgency is live alert state,
            -- not part of its identity. Accept both pre-5.2.4 hashes for this delivery
            -- only. Keep the original revision semantics for every other category.
            select category,code,title,detail,urgent,due,
                case when category='operations' then array[
                    encode(sha256(convert_to(jsonb_build_array(category,version,@login,@version,@demo)::text,'UTF8')),'hex'),
                    encode(sha256(convert_to(jsonb_build_array(category,code,title,version,true)::text,'UTF8')),'hex'),
                    encode(sha256(convert_to(jsonb_build_array(category,code,title,version,false)::text,'UTF8')),'hex')
                ] else array[
                    encode(sha256(convert_to(jsonb_build_array(category,code,title,version,urgent)::text,'UTF8')),'hex')
                ] end as receipt_keys
            from messages
        )
        """;

    public async Task<JsonObject> List(Staff user,bool onsite,string category,string filter,int page,string q,CancellationToken ct)
    {
        if(category is not ("" or "workflow" or "result" or "purchase" or "stock" or "transfers" or "analytics" or "mdm" or "automation" or "operations" or "freeze" or "linecase" or "andon" or "eam" or "sop" or "ebr")
            || filter is not ("" or "unread" or "urgent") || page is <0 or >1000000 || q.Length>96)
            throw new Rule("请检查消息类别、状态和搜索条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Scope(db,user,demo,onsite,false,category,filter,q,page);
        return await db.Get(Sources + """
            , board as materialized (
                select category,code,title,detail,urgent,due,receipt_keys[1] token,
                    exists(select 1 from message_receipts r where r.login=@login
                        and r.simulated=@simulated and r.token=any(v.receipt_keys)) seen
                from visible v
            ), selected as (
                select * from board where (@category='' or category=@category)
                 and (@filter='' or (@filter='unread' and not seen) or (@filter='urgent' and urgent))
                 and (@q='' or strpos(lower(concat_ws(' ',code,title,detail)),lower(@q))>0)
            )
            select count(*) total,count(*) filter(where not seen) unread,count(*) filter(where urgent) urgent,
              (select count(*) from selected) matched,
              coalesce((select json_agg(x) from (
                  select * from selected order by urgent desc,
                    case when category='result' or (category='transfers' and not urgent) then 1 else 0 end,
                    case when category in ('transfers','result') then -extract(epoch from due) else extract(epoch from due) end,
                    category,code,token limit 20 offset @skip
              ) x),'[]') items from board
            """,scope);
    }

    public async Task<object> Mark(Staff user,bool onsite,MessageReceipt receipt,CancellationToken ct)
    {
        var tokens=receipt.Tokens;
        if(tokens is not {Length:>=1 and <=20} || tokens.Any(t=>t==null || t.Length!=64 || !t.All(char.IsAsciiHexDigit))
            || tokens.Distinct().Count()!=tokens.Length) throw new Rule("请选择当前页内的消息");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Scope(db,user,demo,onsite,true,tokens:tokens);
        // Validate and apply the entire selection against one authorized snapshot.
        // Two aliases for the same delivery must not count as two visible rows.
        const string selection = """
            , chosen as materialized (
                select receipt_keys from visible where receipt_keys && @tokens
            ), valid as (
                select count(*) n from chosen having count(*)=cardinality(@tokens)
            ), applied as (
            """;
        const string seen = """
            insert into message_receipts(login,simulated,token)
            select @login,@simulated,receipt_keys[1] from chosen cross join valid
            on conflict do nothing
            """;
        const string unread = """
            delete from message_receipts r using chosen c,valid
            where r.login=@login and r.simulated=@simulated and r.token=any(c.receipt_keys)
            """;
        if (!await db.Exists(Sources + selection + (receipt.Seen ? seen : unread) +
            ") select 1 from valid", scope))
            throw new Rule("消息已变化或不再可见，请刷新后重试",409);
        await tx.CommitAsync(ct);
        return new {count=tokens.Length,receipt.Seen};
    }
}
