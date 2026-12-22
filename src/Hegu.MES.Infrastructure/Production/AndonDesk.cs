namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class AndonDesk(NpgsqlDataSource source, bool demo)
{
    sealed record Scope(int[]? Lines,AndonRole Role,DateTimeOffset? Until=null);

    async Task<Scope> Access(Db db,Staff staff,bool write)
    {
        if(!await staff.Valid(db,demo,write)) throw AccessProfile.Denied();
        if(staff.Role!="custom") return new(null,AndonRole.For(staff.Role));
        var profile=await ScopedAccess.Load(db,staff);
        var now=DateTimeOffset.UtcNow;
        if(!profile.Roles.Any(r=>r.Menus.Contains("andon") && (r.Until==null || r.Until>now))) throw AccessProfile.Denied();
        var until=new List<DateTimeOffset>();
        bool Has(string action)
        {
            try {
                var grant=profile.Authorize(action,now);
                if(grant.Until.HasValue)until.Add(grant.Until.Value);
                return true;
            } catch(Rule) { return false; }
        }
        var role=new AndonRole(Has("andonCall"),Has("andonHandle"),Has("andonDispatch"),false);
        return new(profile.Lines,role,until.Count>0 ? until.Min() : null);
    }

    const string Candidates="""
        select u.login,u.full_name as name from users u
        where u.enabled and (u.role_key in ('admin','leader','warehouse','operator','qc','mechanic') or exists(
          select 1 from current_access p cross join lateral jsonb_array_elements(p.roles) r
          where p.login=u.login and @line=any(p.lines) and r->'menus' ? 'andon'
          and r->'actions' ? 'andonHandle' and r->>'template' in ('leader','warehouse','operator','qc','mechanic')))
        union all
        select login,name from (values ('admin','管理员'),('leader','生产主管'),('operator','产线线长'),
          ('warehouse','仓管员'),('qc','质检员')) a(login,name) where @demo
        """;

    public async Task<JsonObject> Read(Staff staff,TerminalIdentity client,int line,long ticket,long before,
        string filter,string kind,int days,long older,CancellationToken ct)
    {
        if(line<0 || ticket<0 || before<0 || older<0 || days is not (1 or 7 or 30) ||
           filter is not ("active" or "mine" or "history" or "late") || kind!="" && !AndonCall.ValidKind(kind))
            throw new Rule("请核对安灯查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,staff,false);
        if(scope.Lines!=null && line>0 && !scope.Lines.Contains(line))throw AccessProfile.Denied();
        var args=new {line,ticket,before,filter,kind,days,older,staff.Login,unrestricted=scope.Lines==null,
            lines=scope.Lines??[],simulate=staff.IsDemo,terminal=client.Browser,proof=client.Proof,call=scope.Role.Call};
        var data=await db.Get("""
            with visible as (
              select l.id,l.name,coalesce(p.minutes,5) minutes,coalesce(p.revision,0) revision
              from lines l left join andon_policy p on p.line=l.id where @unrestricted or l.id=any(@lines)
            ), page as (
              select c.*,v.name,(select json_build_object('ticket',x.ticket,'status',j.status)
                from eam_jobs x join repair_jobs j using(ticket) where x.andon=c.id) repair,c.state='待响应' and c.due<=now() late,
                floor(extract(epoch from c.responded-c.opened)) seconds
              from andon_calls c join visible v on v.id=c.line
              where (@line=0 or c.line=@line) and (@ticket=c.id or (@ticket=0
                and (@kind='' or c.kind=@kind) and (@before=0 or c.id<@before)
                and case @filter when 'history' then c.closed is not null
                  when 'mine' then c.closed is null and (c.owner=@login or c.caller=@login)
                  when 'late' then c.state='待响应' and c.due<=now()
                  else c.closed is null end))
              order by c.id desc limit 21
            ), stats as (
              select c.kind,count(*) total,count(*) filter(where state='已撤销') cancelled,
                count(*) filter(where responded is not null) answered,
                count(*) filter(where coalesce(responded,closed,now())>=due and state<>'已撤销') late,
                round(avg(extract(epoch from responded-opened))) response,
                round(avg(extract(epoch from resolved-opened))) handling,
                count(rating) rated,round(avg(rating),2) stars
              from andon_calls c join visible v on v.id=c.line
              where c.opened>=now()-make_interval(days=>@days) and (@line=0 or c.line=@line)
              group by c.kind
            )
            select now() as now,
              (select json_build_object('active',count(*),'late',count(*) filter(where c.state='待响应' and c.due<=now()),
                'mine',count(*) filter(where c.caller=@login or c.owner=@login),
                'waiting',count(*) filter(where c.state='待响应'))
                from andon_calls c join visible v on v.id=c.line where c.closed is null and (@line=0 or c.line=@line)
                  and (@kind='' or c.kind=@kind)) counts,
              coalesce((select json_agg(v order by id) from visible v),'[]') lines,
              coalesce((select json_agg(s order by s.line,s.device) from andon_stations s join visible v on v.id=s.line
                where @call and ((@simulate and not exists(select 1 from terminals t where t.line=s.line))
                or exists(select 1 from terminals t where t.line=s.line and t.device=s.device and t.active
                  and t.terminal=@terminal and t.proof=@proof))),'[]') stations,
              coalesce((select json_agg(c order by id desc) from page c),'[]') items,
              coalesce((select json_agg(s order by kind) from stats s),'[]') stats,
              coalesce((select json_agg(e order by revision desc) from (
                select a.revision,a.actor,a.owner,a.created,a.state,a.note,a.rating,a.action
                from andon_events a join page p on p.id=a.ticket where a.ticket=@ticket
                  and (@older=0 or a.revision<@older) order by a.revision desc limit 21) e),'[]') events
            """,args);
        if(ticket!=0 && data["items"]!.AsArray().Count==0)throw AccessProfile.Denied();
        if(ticket!=0 && scope.Role.Dispatch)
        {
            var targetLine=data["items"]![0]!["line"]!.GetValue<int>();
            data["people"]=JsonNode.Parse(await db.Scalar("select coalesce(json_agg(p order by login),'[]') from ("+
                Candidates+") p",new {line=targetLine,demo}));
        }
        data["permissions"]=JsonSerializer.SerializeToNode(scope.Role,JsonSerializerOptions.Web);
        return data;
    }

    static string Label(string action)=>action switch
    {
        "call"=>"发起呼叫","assign"=>"派单","accept"=>"响应接单","progress"=>"处理记录",
        "resolve"=>"提交处理","rate"=>"评价关闭","rework"=>"退回返工","cancel"=>"撤销呼叫",
        "configure"=>"调整响应时限",_=>throw new Rule("安灯操作无效")
    };

    public async Task<object> Apply(Staff staff,TerminalIdentity client,AndonAction input,CancellationToken ct)
    {
        var label=Label(input.Action);
        var opening=input.Action=="call";
        var config=input.Action=="configure";
        var note=input.Note?.Trim()??"";
        var target=input.Target?.Trim()??"";
        if(input.Id==Guid.Empty || input.Line<1 || input.Revision<0 || note.Length>300 ||
            (input.Action is "resolve" or "progress" or "cancel" or "rework" or "configure" && note.Length<2) ||
            (opening ? input.Revision!=0 || input.Ticket!=0 || string.IsNullOrWhiteSpace(input.Device)
              || !AndonCall.ValidKind(input.Kind) : config ? input.Minutes is <1 or >240 || input.Ticket!=0 :
              input.Ticket<=0 || input.Revision<=0) || input.Action!="rate" && input.Rating!=0)
            throw new Rule("请核实安灯类别、工位、版本、时限与处置记录");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn, ct);
        var scope=await Access(db,staff,true);
        var role=scope.Role;
        if(scope.Lines!=null && !scope.Lines.Contains(input.Line) || !(input.Action switch {
            "call"=>role.Call, "configure"=>role.Configure, "assign"=>role.Dispatch,
            "rate" or "rework" or "cancel"=>role.Call || role.Dispatch, _=>role.Handle
        }))throw AccessProfile.Denied();
        var actor=staff.Login;
        var signature=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@operation,560))",new {operation=input.Id.ToString()});
        var old=await db.One("select ticket,revision,actor,signature from andon_events where operation=@id",input);
        if(old!=null)
        {
            if(old.Str("actor")!=actor || old.Str("signature")!=signature)throw new Rule("操作号已用于不同请求",409);
            return new {ticket=(long)old.Num("ticket"),revision=old.Int("revision")};
        }
        long? ticket=input.Ticket;
        var revision=input.Revision+1;
        var owner="";
        var state="待响应";
        if(config)
        {
            if(!await db.Exists("select 1 from lines where id=@line for update",input))throw AccessProfile.Denied();
            var count=input.Revision==0
                ? await db.Exec("insert into andon_policy(line,minutes,revision) values(@line,@minutes,1) on conflict do nothing",input)
                : await db.Exec("update andon_policy set minutes=@minutes,revision=revision+1 where line=@line and revision=@revision",input);
            if(count!=1)throw new Rule("响应时限已变化，请刷新",409);
            ticket=null;
            state=input.Minutes+" 分钟";
        }
        else if(opening)
        {
            if(!await db.Exists("select 1 from lines where id=@line for share",input))throw AccessProfile.Denied();
            var device=input.Device.Trim();
            var args=new {input.Line,device,actor,input.Kind,terminal=client.Browser,proof=client.Proof};
            if(!(staff.IsDemo && !await db.Exists("select 1 from terminals where line=@line",args))
                && !await db.Exists("select 1 from terminals where line=@line and device=@device and active and terminal=@terminal and proof=@proof for share",args))
                throw new Rule("请使用本工位已配对的终端呼叫",403);
            var station=await db.Scalar("select station from andon_stations where line=@line and device=@device",args);
            if(station=="")throw new Rule("设备未配置工位",409);
            if(note=="")note=station+" · "+input.Kind+"求助";
            var id=await db.Scalar("""
                insert into andon_calls(line,station,device,batch,kind,caller,summary,opened,due)
                select @line,@station,@device,(select b.code from batches b join orders o on o.code=b.wo
                  where o.line=@line and b.state='生产中'),@kind,@actor,@note,t.opened,
                  t.opened+make_interval(mins=>coalesce((select minutes from andon_policy where line=@line),5))
                from (select clock_timestamp() opened) t on conflict do nothing returning id
                """,new {input.Line,station,device,input.Kind,actor,note});
            if(id=="")throw new Rule("该工位设备已有同类安灯单，请跟进原单",409);
            ticket=long.Parse(id);
        }
        else
        {
            var row=await db.Get("select caller,owner,state,revision from andon_calls where id=@ticket and line=@line for update",input);
            if(row.Int("revision")!=input.Revision)throw new Rule("安灯单已更新，请刷新后核对",409);
            var call=new AndonCall(row.Str("caller"),row.Str("owner"),row.Str("state"));
            var next=call.Advance(input.Action,actor,role,target,input.Rating);
            if(input.Action=="resolve" && await db.Exists("""
                select 1 from eam_jobs x join repair_jobs j using(ticket)
                where x.andon=@ticket and j.status<>'已验收'
                """,new {ticket}))throw new Rule("关联维修单尚未验收，请先完成维修验收",409);
            if(input.Action=="assign" && !await db.Exists("select 1 from ("+Candidates+") p where login=@target",
                new {input.Line,demo,target}))throw new Rule("处理人无本线响应权限",403);
            if(input.Action is "rate" or "rework" && await db.Exists("""
                select 1 from andon_events where ticket=@ticket and actor=@actor and action in ('响应接单','处理记录','提交处理')
                """,new {ticket,actor}))throw new Rule("参与处理的人员不能复核本单",403);
            state=next.State;
            owner=next.Owner;
            await db.Exec("""
                update andon_calls set revision=@revision,state=@state,owner=nullif(@owner,''),
                  responded=case when @action='accept' then clock_timestamp() else responded end,
                  resolved=case when @action='resolve' then clock_timestamp() when @action='rework' then null else resolved end,
                  closed=case when @action in ('rate','cancel') then clock_timestamp() end,
                  rating=nullif(@rating,0)
                where id=@ticket
                """,new {ticket,revision,state,owner,input.Action,input.Rating});
        }
        await db.Exec("""
            insert into andon_events(operation,signature,ticket,line,revision,action,actor,owner,note,state,rating)
             values(@id,@signature,@ticket::bigint,@line,@revision,@label,@actor,nullif(@owner,''),@note,@state,nullif(@rating,0));
            select pg_notify('hegu_change',current_schema())
            """,new {input.Id,signature,ticket,input.Line,revision,label,actor,owner,note,state,input.Rating});
        if(scope.Until<=DateTimeOffset.UtcNow)throw AccessProfile.Denied();
        await tx.CommitAsync(ct);
        return new {ticket=ticket??0,revision};
    }
}
