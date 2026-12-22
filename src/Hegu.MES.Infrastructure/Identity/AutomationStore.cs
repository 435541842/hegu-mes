namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class AutomationStore(NpgsqlDataSource source,bool demo)
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static Rule Stale()=>new("流程或关联资源已变化，请刷新后核对",409);
    static AutomationPlan Plan(JsonObject row)=>row["spec"]!.Deserialize<AutomationPlan>(Wire)!;
    static long Id(JsonObject row)=>row["id"]!.GetValue<long>();

    async Task Admin(Db db,Staff staff,bool write)
    {
        if(staff.Role!="admin" || !await staff.Valid(db,demo,write))throw AccessProfile.Denied();
    }

    public async Task<object> Read(Staff staff,string? flow,string? status,long? before,string? q,CancellationToken ct)
    {
        if(flow?.Length>24 || status?.Length>10 || before is <1 || q?.Length>96)throw new Rule("查询条件无效");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn);
        await Admin(db,staff,false);
        return await db.Get("""
          select
           (select count(*) from auto_flows where enabled) active,
           (select count(*) from auto_runs where state='待审批') waiting,
           (select count(*) from auto_runs where state='失败') failed,
           (select count(*) from auto_runs where created>=current_date) today,
           coalesce((select jsonb_agg(t order by code) from (
             select f.*,p.spec,p.publisher,p.note,p.created,
                f.form is not null and (not coalesce(e.enabled,false) or e.current_version<>(p.spec->>'formVersion')::int) stale
             from auto_flows f join auto_plans p using(code,version) left join ext_forms e on e.code=f.form
           ) t),'[]') flows,
           coalesce((select jsonb_agg(t order by code) from (
             select f.code,v.version,v.definition->>'title' title,v.definition->'fields' fields,
               v.definition->'rules' rules,(v.definition->>'columns')::int as columns
             from ext_forms f join ext_versions v on v.code=f.code and v.version=f.current_version where f.enabled
           ) t),'[]') forms,
           coalesce((select jsonb_agg(t order by kind) from (
             select kind,version from wf_current where enabled and kind=any(@kinds)
           ) t),'[]') approvals,
           coalesce((select jsonb_agg(t order by name) from (
             select id,revision,design->>'name' name from report_designs
             where login=@login and simulated=@sim and role_key='admin' and actor_version=@actorVersion
           ) t),'[]') reports,
           coalesce((select jsonb_agg(t order by id desc) from (
             select r.*,p.spec->>'name' name,c.status approval,c.due deadline,c.reminded,
               (select jsonb_agg(h order by h.id) from auto_logs h where h.run=r.id) logs
             from auto_runs r join auto_plans p using(code,version) left join wf_cases c on c.ticket=r.ticket
             where (@flow='' or r.code=@flow) and (@status='' or state=@status) and (@before=0 or id<@before)
               and (@q='' or strpos(lower(concat_ws(' ',r.event,r.ticket,r.actor,r.code)),lower(@q))>0)
             order by r.id desc limit 21
           ) t),'[]') runs,
           coalesce((select jsonb_agg(t order by version desc) from (
             select code,version,spec,publisher,note,created from auto_plans where code=@flow order by version desc limit 30
           ) t),'[]') history
          """,new{flow=flow??"",status=status??"",before=before??0,q=q?.Trim()??"",staff.Login,
            sim=staff.IsDemo,actorVersion=staff.Version,kinds=ApprovalRoute.Kinds.Skip(3).ToArray()});
    }

    static async Task<ExtensionForm?> Validate(Db db,Staff user,AutomationPlan plan)
    {
        ExtensionForm? form=null;
        if(plan.Trigger=="表单")
        {
            ExtensionForm.Code(plan.Form);
            var row=await db.One("""
                select v.definition from ext_forms f join ext_versions v on f.code=v.code and v.version=f.current_version
                where f.enabled and f.code=@form and v.version=@formVersion for update of f
                """,new{plan.Form,plan.FormVersion})??throw Stale();
            form=row["definition"]!.Deserialize<ExtensionForm>(Wire);
        }
        plan.Validate(form);
        foreach(var branch in plan.Paths())
        {
            if(!string.IsNullOrEmpty(branch.Approval) && !await db.Exists(
              "select 1 from wf_current where kind=@approval and version=@version and enabled",new{branch.Approval,branch.Version}))
                throw Stale();
            foreach(var s in branch.Steps.Where(x=>x.Kind=="报表"))
                if(!await db.Exists("""
                    select 1 from report_designs where id=@report and revision=@revision and login=@login
                      and actor_version=@version and role_key='admin' and simulated=@sim
                    """,new{s.Report,s.Revision,user.Login,user.Version,sim=user.IsDemo}))throw Stale();
        }
        return form;
    }

    public async Task<object> Change(Staff staff,AutomationEdit input,CancellationToken ct)
    {
        ExtensionForm.Code(input.Code);
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        await Admin(db,staff,true);
        var key=new{input.Code,input.Revision,input.Run,staff.Login};
        var label=input.Op switch{
            "test"=>"模拟","publish"=>"发布","pause"=>"暂停","retry"=>"重试","stop"=>"终止","today"=>"执行今日计划",
            _=>throw new Rule("不支持的编排操作")};
        if(input.Op=="test")
        {
            var plan=input.Plan??throw new Rule("请配置流程");
            var form=await Validate(db,staff,plan);
            var values=form?.Evaluate(input.Values)??new();
            var route=plan.Route(form,values);
            var path=plan.Resolve(route);
            return new {match=route[0]=='Y',route,path,amount=AutomationPlan.AmountOf(path,values)};
        }
        var reason=GovernancePolicy.Reason(input.Note);
        if(input.Op is "retry" or "stop")
        {
            var state=input.Op=="retry"?"待执行":"已终止";
            var step=await db.Scalar("""
              update auto_runs set state=@state,failures=0,revision=revision+1,changed=now(),
                due=case when @state='待执行' then now() end
              where id=@run and code=@code and revision=@revision and state='失败' returning step
              """,new{input.Code,input.Revision,input.Run,state});
            if(step=="")throw Stale();
            await Log(db,input.Run,int.Parse(step),staff.Login,label+" · "+reason);
        }
        else
        {
            await db.Exec("select pg_advisory_xact_lock(hashtextextended(current_schema()||'.automate',0))");
            // Submissions lock the form before the flow. Publish in the same order.
            if(input.Op=="publish")await Validate(db,staff,input.Plan??throw new Rule("请配置流程"));
            var current=await db.One("""
                select f.*,p.spec,p.publisher,p.actor_version from auto_flows f join auto_plans p using(code,version)
                where f.code=@code for update of f
                """,key);
            if((current?.Int("revision")??0)!=input.Revision)throw Stale();
            if(input.Op=="publish")
            {
                var plan=input.Plan??throw new Rule("请配置流程");
                if(current==null && await db.Exists("select 1 from auto_flows offset 99"))throw new Rule("本厂最多 100 个流程");
                if(plan.Trigger=="表单" && await db.Exists("select 1 from auto_flows where enabled and form=@form and code<>@code",
                    new{plan.Form,input.Code}))throw new Rule("该表单已绑定其他流程",409);
                var version=(current?.Int("version")??0)+1;
                DateTimeOffset? due=plan.Trigger=="每日"?AutomationPlan.Next(plan.Hour,DateTimeOffset.UtcNow):null;
                await db.Exec("""
                  insert into auto_plans(code,version,spec,publisher,actor_version,note)
                  values(@code,@version,@spec::jsonb,@login,@actorVersion,audit_mask(@reason));
                  insert into auto_flows(code,version,revision,enabled,form,due)
                  values(@code,@version,@revision+1,true,@form,@due)
                  on conflict(code) do update set version=@version,revision=@revision+1,enabled=true,form=@form,due=@due
                  """,new{input.Code,input.Revision,version,spec=JsonSerializer.Serialize(plan,Wire),staff.Login,
                    actorVersion=staff.Version,reason,form=plan.Trigger=="表单"?plan.Form:null,due});
            }
            else if(current==null || !current.Flag("enabled"))throw Stale();
            else if(input.Op=="pause")
                await db.Exec("update auto_flows set enabled=false,revision=revision+1,due=null where code=@code",key);
            else
            {
                if(Plan(current).Trigger!="每日" || current.Str("publisher")!=staff.Login || current.Str("actor_version")!=staff.Version)
                    throw AccessProfile.Denied();
                if(!await Daily(db,current,DateTimeOffset.UtcNow))throw new Rule("该流程今日已触发，请在执行日志中查看",409);
            }
        }
        await db.Exec("""
            insert into audit_trail(actor,kind,subject,target,reason)
            values(@login,'变更',@title,@target,audit_mask(@reason))
            """,new{staff.Login,title="业务自动化 · "+label,target=input.Code+(input.Run>0?" #"+input.Run:""),reason});
        await tx.CommitAsync(ct);
        return new {label};
    }
}

