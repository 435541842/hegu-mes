namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using Npgsql;

static partial class Workflow
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static string Json(object value)=>JsonSerializer.Serialize(value,Wire);
    static string Note(string? note){
        var text=note?.Trim()??"";
        if(text.Length is <2 or >200 || text.Any(char.IsControl))throw new Rule("请填写 2 至 200 字的办理说明");
        return text;
    }
    static Task<int> History(Db db,string ticket,string operation,int step,string actor,string decision,string note,
        string owner="",string target="")=>db.Exec("""
        insert into wf_history(ticket,operation,step,actor,decision,note,owner,target)
        values(@ticket,@operation,@step,@actor,@decision,@note,@owner,@target)
        """,new{ticket,operation,step,actor,decision,note,owner,target});

    internal static async Task<string?> Start(Db db,string kind,string requester,string title,decimal? amount,string reference,object payload,string zone="",int? expectedVersion=null,bool demo=false)
    {
        await db.Exec("select pg_advisory_xact_lock_shared(hashtextextended(@kind,3901))",new{kind});
        var template=await db.One("select * from wf_current where kind=@kind and enabled",new{kind});
        if(template==null)return null;
        if(amount==null)throw new Rule("已启用采购审批，请提供单价以确定金额分支");
        if(expectedVersion!=null && expectedVersion!=template.Int("version"))
            throw new Rule("审批模板已更新，请联系管理员重新发布自动化流程",409);
        var routes=template["branches"]!.Deserialize<ApprovalBranch[]>(Wire)!;
        var branch=ApprovalRoute.Choose(routes,amount.Value,requester,zone);
        if(expectedVersion!=null)
        {
            var people=await PeopleList(db,demo);
            if(branch.Steps.SelectMany(s=>s.People).Any(login=>!people.Any(p=>p.Login==login && Eligible(p,kind))))
                throw new Rule("当前审批人授权已失效，请核对流程模板",409);
        }
        var ticket="WF-"+Guid.NewGuid().ToString("N");
        var version=template.Int("version");
        if(await db.Exec("""
            insert into wf_cases(ticket,kind,version,requester,title,amount,reference,payload,route,due)
            values(@ticket,@kind,@version,@requester,@title,@amount,@reference,@payload::jsonb,@route::jsonb,clock_timestamp()+@minutes*interval '1 minute')
            on conflict do nothing
            """,new{ticket,kind,version,requester,title,amount,reference,payload=Json(payload),route=Json(branch),minutes=branch.Steps[0].Minutes})!=1)
            throw new Rule("相同业务单据或凭证正在审批",409);
        foreach(var (index,node) in branch.Steps.Index()){
            await db.Exec("""
                insert into wf_tasks(ticket,step,owner,assignee)
                select @ticket,@index,p,p from unnest(@people::text[]) p
                """,new{ticket,index,node.People});
        }
        await History(db,ticket,"start-"+ticket,0,requester,"提交",$"模板 v{version} · 金额 ≥ {branch.Minimum} 元");
        return ticket;
    }

    internal static async Task CancelPurchase(Db db,string code,string actor,string operation,string note)
    {
        var item=await db.One("""
            select ticket,step from wf_cases where reference=@code and kind='采购' and requester=@actor and status='待审批' for update
            """,new{code,actor});
        if(item!=null)await db.Exec("update wf_cases set status='已撤销',changed=clock_timestamp(),revision=revision+1 where ticket=@ticket",new{ticket=item.Str("ticket")});
        if(item!=null)await History(db,item.Str("ticket"),operation,(int)item.Num("step"),actor,"撤销",note);
    }

    sealed record Person(string Login,string Name,bool Purchase,bool Finance,bool General);
    static async Task<Person[]> PeopleList(Db db,bool demo)
    {
        var rows=await db.Scalar("""
          with eligible as (
             select u.login,u.full_name name,u.role_key role,
              exists(select 1 from jsonb_array_elements(a.roles) r where r->'menus' ? 'workflow') and
                a.zones @> array['原料库','冷库','包材库']::text[] and not exists(select 1 from lines l where not(l.id=any(a.lines))) as wf,
              exists(select 1 from jsonb_array_elements(a.roles) r where r->'menus' ? 'purchase' and r->'actions' ? 'poApprove') and
              exists(select 1 from jsonb_array_elements(a.roles) r where r->'menus' ? 'purchase' and r->'actions' ? 'poReject') as po,
              exists(select 1 from jsonb_array_elements(a.roles) r where r->'menus' ? 'finance' and r->'actions' ? 'payment') as ap
             from users u left join current_access a on a.login=u.login where u.enabled
          )
          select coalesce(json_agg(x order by login),'[]')::text from (
            select login,name,role in ('admin','leader') or coalesce(wf and po,false) purchase,
              role='admin' or coalesce(wf and ap,false) finance,true general
            from eligible where role in ('admin','leader') or (role='custom' and wf)
          ) x
          """);
        var result=JsonSerializer.Deserialize<List<Person>>(rows,Wire)!;
        if(demo){
            result.Add(new("admin","管理员",true,true,true));
            result.Add(new("leader","生产主管",true,false,true));
        }
        return result.ToArray();
    }
    static bool Eligible(Person p,string kind)=>kind switch{
        "采购"=>p.Purchase,"付款" or "退款"=>p.Finance,_=>p.General
    };
    static async Task<object> Publish(Db db,Staff user,bool demo,WorkflowRequest input,string note)
    {
        if(user.Role!="admin")throw AccessProfile.Denied();
        var kind=input.Kind??"";
        if(!ApprovalRoute.Kinds.Contains(kind) || input.Enabled==null)throw new Rule("请选择模板与启用状态");
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@kind,3901))",new{kind});
        var prev=await db.One("select * from wf_current where kind=@kind",new{kind});
        if((prev?.Int("version")??0)!=input.Revision)throw new Rule("模板已更新，请刷新后再发布",409);
        ApprovalBranch[]? routes;
        try{routes=input.Enabled.Value?input.Branches?.Deserialize<ApprovalBranch[]>(Wire):prev?["branches"]?.Deserialize<ApprovalBranch[]>(Wire);}
        catch(JsonException){throw new Rule("流程节点格式无效");}
        ApprovalRoute.Validate(routes);
        if(input.Enabled.Value){
            if(kind!="采购" && routes!.Any(b=>b.Zone!=""))throw new Rule("只有采购流程可指定仓区分支");
            var people=(await PeopleList(db,demo)).Where(x=>Eligible(x,kind)).Select(x=>x.Login).ToHashSet();
            if(routes!.Any(b=>b.Steps.Any(n=>n.People.Any(p=>!people.Contains(p)))))
                throw new Rule("请使用当前有效、具备该业务权限的审批人");
        }
        var version=input.Revision+1;
        await db.Exec("""
            insert into wf_templates(kind,version,enabled,branches,actor,note)
            values(@kind,@version,@enabled,@branches::jsonb,@actor,@note)
            """,new{kind,version,input.Enabled,branches=Json(routes!),actor=user.Login,note});
        return new{version};
    }

    public static async Task<JsonObject> Write(NpgsqlDataSource source,Staff user,bool demo,WorkflowRequest input)
    {
        if(user.Role=="viewer")throw AccessProfile.Denied();
        if(input.Id==Guid.Empty)throw new Rule("请提供操作编号");
        var note=Note(input.Note);
        var id=input.Id.ToString();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input,Wire)));
        await using var conn=await source.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        var db=new Db(conn);
        if(!await user.Valid(db,demo,true))throw new Rule("请重新登录",401);
        if(user.Role=="custom" && !(await ScopedAccess.Load(db,user)).Roles.Any(r=>r.Menus.Contains("workflow")))
            throw AccessProfile.Denied();
        var audit=new AuditRepository(db);
        await audit.LockOperation(id);
        var previous=await db.One("select * from wf_commands where id=@id",new{input.Id});
        if(previous!=null){
            if(user.Login!=previous.Str("actor") || digest!=previous.Str("digest"))throw new Rule("操作编号冲突",409);
            return previous["result"]!.AsObject();
        }
        if(await audit.FindReceipt(id)!=null)throw new Rule("操作编号已使用",409);
        object result;
        if(input.Action=="publish")result=await Publish(db,user,demo,input,note);
        else if(input.Action=="submit"){
            if(!ApprovalRoute.Kinds.Skip(3).Contains(input.Kind) || string.IsNullOrWhiteSpace(input.Title) ||
               input.Title.Length>80 || input.Title.Any(char.IsControl) || input.Amount is not decimal amount ||
               amount<0 || amount>99999999999999m || decimal.Round(amount,2)!=amount)throw new Rule("请核对申请主题和金额");
            var ticket=await Start(db,input.Kind!,user.Login,input.Title.Trim(),amount,"",new{note})??throw new Rule("当前模板未启用");
            result=new{ticket,status="待审批"};
        }else result=await Act(db,conn,user,demo,input,note,id,digest);
        var response=JsonSerializer.SerializeToNode(result,Wire)!.AsObject();
        response["id"]=id;
        await db.Exec("insert into wf_commands values(@id,@actor,@digest,@result::jsonb)",new{input.Id,actor=user.Login,digest,result=response.ToJsonString()});
        await tx.CommitAsync();
        return response;
    }
}

