namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class LineCaseDesk(NpgsqlDataSource source, bool demo)
{
    sealed record Scope(int[]? Lines, bool Manage, bool Review, DateTimeOffset? Until)
    {
        public bool All => Lines==null;
    }

    async Task<Scope> Access(Db db,Staff staff,string? action=null)
    {
        var write=action!=null;
        if (!await staff.Valid(db,demo,write)) throw AccessProfile.Denied();
        if (staff.Role=="custom")
        {
            var profile=await ScopedAccess.Load(db,staff);
            RoleGrant? May(string action)
            {
                try { return profile.Authorize(action,DateTimeOffset.UtcNow); }
                catch (Rule) { return null; }
            }
            var lead=May("lineStop");
            var review=May("lineResume");
            var required=action is "approve" or "reject" ? review : lead;
            if (write && required==null || lead==null && review==null && May("feed")==null &&
                May("freeze")==null && May("reconcile")==null) throw AccessProfile.Denied();
            return new(profile.Lines,lead!=null,review!=null,required?.Until);
        }
        var manage=staff.Role=="admin" || staff.Role=="leader" && (staff.IsDemo
            ? await db.Exists("select 1 from settings where supervisor_enabled for share") : staff.Emergency);
        if (!manage && (write || staff.Role is not ("operator" or "worker" or "leader" or "qc" or "warehouse")))
            throw AccessProfile.Denied();
        return new(null,manage,manage,null);
    }

    public async Task<object> Read(Staff staff,bool history,int line,long before,long ticket,int older,bool summary,CancellationToken ct)
    {
        if (line<0 || before<0 || ticket<0 || older<0) throw new Rule("请检查产线、单号或分页位置");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,staff);
        if (!scope.All && line>0 && !scope.Lines!.Contains(line)) throw AccessProfile.Denied();
        var args=new {unrestricted=scope.All,lines=scope.Lines??[],line,before,ticket,older,history};
        if (summary)
            return await db.Get("""
                select coalesce(json_agg(row_to_json(x) order by x.line),'[]') active from (
                  select id,line,owner,revision,applicant,due<now() overdue from line_cases
                  where resumed is null and (@unrestricted or line=any(@lines))
                ) x
                """,args);
        var data=await db.Get("""
            with visible as materialized (
                select l.id,l.name,b.code batch from lines l
                left join orders o on o.line=l.id and o.state='生产中'
                left join batches b on b.wo=o.code and b.state='生产中'
                where @unrestricted or l.id=any(@lines)
            ), page as (
                select c.*,v.name,coalesce(c.resumed,now())>c.due overdue,
                    greatest(0,floor(extract(epoch from (coalesce(c.resumed,now())-c.opened))/60)) minutes
                from line_cases c join visible v on v.id=c.line
                where (@line=0 or c.line=@line) and (@before=0 or c.id<@before)
                  and ((@ticket=0 and (c.resumed is not null)=@history) or c.id=@ticket)
                order by c.id desc limit 21
            )
            select coalesce((select json_agg(v order by id) from visible v),'[]') lines,
              coalesce((select json_agg(p order by id desc) from page p),'[]') items,
              coalesce((select json_agg(r order by r.line,r.kind,r.ref) from line_risks r
                join visible v on v.id=r.line where (@line=0 or r.line=@line) and not @history),'[]') risks,
              coalesce((select json_agg(h order by revision desc) from (
                select e.revision,e.actor,e.owner,e.note,e.action,e.created,e.shift,e.risks
                from line_case_events e join page p on p.id=e.ticket
                where e.ticket=@ticket and (@older=0 or e.revision<@older)
                order by e.revision desc limit 21
              ) h),'[]') events
            """,args);
        var items=data["items"]!.AsArray();
        data["more"]=items.Count>20;
        if (items.Count>20) items.RemoveAt(20);
        data["manage"]=scope.Manage;
        data["review"]=scope.Review;
        return data;
    }

    static string Label(string action) => action switch
    {
        "stop"=>"现场停线", "takeover"=>"接管处置", "progress"=>"记录整改", "request"=>"申请复产",
        "withdraw"=>"撤回申请", "approve"=>"批准复产", "reject"=>"驳回申请",
        _=>throw new Rule("无效的现场操作")
    };

    public async Task<object> Apply(Staff staff,LineCaseAction input,CancellationToken ct)
    {
        var label=Label(input.Action);
        var opening=input.Action=="stop";
        var note=input.Note?.Trim();
        if (input.Id==Guid.Empty || input.Line<=0 || note?.Length is null or <4 or >300 ||
            (opening ? input.Ticket!=0 || input.Revision!=0 || input.Minutes is <1 or >1440 ||
              input.Cause is not ("物料" or "质检" or "设备" or "离线" or "其他") :
              input.Ticket<=0 || input.Revision<=0))
            throw new Rule("请核对产线、类别、处置时限、版本并填写 4 至 300 字的现场记录");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,staff,input.Action);
        if (!scope.All && !scope.Lines!.Contains(input.Line)) throw AccessProfile.Denied();
        var actor=staff.Login;
        var signature=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@operation,540))",new {operation=input.Id.ToString()});
        var prior=await db.One("select ticket,revision,actor,signature from line_case_events where operation=@id",input);
        if (prior!=null)
        {
            if (prior.Str("actor")!=actor || prior.Str("signature")!=signature) throw new Rule("操作号已用于不同请求",409);
            return new {ticket=(long)prior.Num("ticket"),revision=prior.Int("revision")};
        }
        // A stop fences production (FOR SHARE), while a concurrent freeze may still
        // record its risk (KEY SHARE) without waiting behind the grant it holds.
        // Only approval must fence both before taking its final risk snapshot.
        var lockLine=input.Action=="approve" ? "select 1 from lines where id=@line for update"
            : "select 1 from lines where id=@line for no key update";
        if (!await db.Exists(lockLine,input)) throw AccessProfile.Denied();
        var ticket=input.Ticket;
        var revision=input.Revision+1;
        if (opening)
        {
            if (await db.Exists("select 1 from line_cases where line=@line and resumed is null",input))
                throw new Rule("该产线已停线，请在现有停线单跟进",409);
            ticket=long.Parse(await db.Scalar("""
                insert into line_cases(line,batch,cause,reason,reporter,owner,due)
                values(@line,(select b.code from batches b join orders o on o.code=b.wo
                    where o.line=@line and b.state='生产中'),@cause,@note,@actor,@actor,
                    clock_timestamp()+make_interval(mins=>@minutes)) returning id
                """,new {input.Line,input.Cause,note,actor,input.Minutes}));
            await db.Exec("""
                update grants g set blocked=true from allocations a join batches b on b.code=a.batch
                  join orders o on o.code=b.wo
                where g.active and g.allocation=a.id and o.line=@line
                """,input);
        }
        var row=await db.Get("""
            select owner,applicant,resumed,revision from line_cases where id=@ticket and line=@line for update
            """,new {ticket,input.Line});
        if (!opening && row.Int("revision")!=input.Revision) throw new Rule("处置记录已更新，请刷新后核实",409);
        var risks=await db.Scalar("""
            select coalesce(jsonb_agg(r order by kind,ref),'[]')::text from line_risks r where line=@line
            """,input);
        var state=new LineCase(row.Str("owner"),row.Str("applicant"),row.Str("resumed")!="");
        if (!opening)
        {
            state=state.Advance(input.Action,actor,risks!="[]");
            await db.Exec("""
                update line_cases set owner=@owner,applicant=nullif(@applicant,''),revision=@revision,
                    reviewer=case when @closed then @actor end,
                    resumed=case when @closed then clock_timestamp() end where id=@ticket
                """,new {state.Owner,state.Applicant,state.Closed,actor,revision,ticket});
        }
        await db.Exec("""
            insert into line_case_events(ticket,revision,operation,signature,action,actor,owner,note,risks)
            values(@ticket,@revision,@id,@signature,@label,@actor,@owner,@note,@risks::jsonb);
            select pg_notify('hegu_change',current_schema())
            """,new {ticket,revision,input.Id,signature,label,actor,state.Owner,note,risks});
        if (scope.Until<=DateTimeOffset.UtcNow) throw AccessProfile.Denied();
        await tx.CommitAsync(ct);
        return new {ticket,revision};
    }
}
