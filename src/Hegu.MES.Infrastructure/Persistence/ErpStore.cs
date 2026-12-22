namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

sealed partial class ErpStore(NpgsqlDataSource source,PrintRoutes routes,ICommandInputs inputs) : IErp
{
    static string Digest(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    static void Admin(Staff actor)
    {
        if(actor.Role!="admin")throw AccessProfile.Denied();
    }
    static string Reason(string? value)
    {
        string note=value?.Trim()??"";
        if(note.Length is <2 or >160 || note.Any(char.IsControl))throw new Rule("请填写操作原因，限 2 至 160 字");
        return note;
    }
    internal static Task<int> Log(Db db,string client,string actor,string action,string reference,string result,string detail)=>
        db.Exec("""
            insert into erp_log(client,actor,action,reference,result,detail)
            values(@client,@actor,@action,@reference,@result,@detail)
            """,new{client,actor,action,reference,result,detail});

    public async Task<JsonObject> Change(Staff staff,ErpClientChange change)
    {
        Admin(staff);
        var code=(change.Code??"").Trim().ToUpperInvariant();
        var name=(change.Name??"").Trim();
        var note=Reason(change.Note);
        if(!GroupWorkflow.Code(code) || change.Revision<0)throw new Rule("请核对接入编码或版本");
        if(change.Action=="create"){
            ErpPolicy.CheckScopes(change.Scopes);
            if(change.Revision!=0 || name.Length is <1 or >60 || !ErpPolicy.Adapters.Contains(change.Adapter) ||
              change.Push && !change.Scopes!.Intersect(ErpPolicy.Outbound).Any())throw new Rule("请检查系统名称、适配器或出站授权");
        }
        var secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var conn=await source.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        var db=new Db(conn);
        var sql=change.Action switch {
            "create"=>"""
              insert into erp_clients(code,name,adapter,scopes,digest,push) values(@code,@name,@adapter,@scopes,@digest,@push)
              on conflict do nothing
              """,
            "rotate"=>"update erp_clients set digest=@digest,revision=revision+1 where code=@code and revision=@revision",
            "enable" or "disable"=>"update erp_clients set enabled=not enabled,revision=revision+1 where code=@code and revision=@revision and enabled<>@enabled",
            _=>throw new Rule("接入操作无效")
        };
        if(await db.Exec(sql,new{code,name,adapter=change.Adapter??"",scopes=change.Scopes??Array.Empty<string>(),
           digest=Digest(secret),change.Push,change.Revision,enabled=change.Action=="enable"})!=1)
            throw new Rule("编号已存在或配置发生变化，请刷新核对",409);
        await Log(db,code,staff.Login,change.Action,"","成功",note);
        await tx.CommitAsync();
        var result=new JsonObject{["revision"]=change.Revision+1};
        if(change.Action is "create" or "rotate")result["secret"]=secret;
        return result;
    }

    async Task<JsonObject> Call(string client,string bearer,string action,string reference,
        Func<Db,NpgsqlConnection,JsonObject,Task<JsonObject>> execute)
    {
        await using var conn=await source.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        var db=new Db(conn);
        var authorized=false;
        try
        {
            var row=await db.One("select adapter,scopes,push,digest from erp_clients where code=@client and enabled for share",new{client});
            if(row==null || bearer.Length!=71 || !bearer.StartsWith("Bearer ",StringComparison.Ordinal) ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(row.Str("digest")),Convert.FromHexString(Digest(bearer[7..]))))
                throw new Rule("开放接口凭据无效或已停用",403);
            authorized=true;
            var result=await execute(db,conn,row);
            if(action!="claim" || result.ContainsKey("id"))
                await Log(db,client,"ERP",action,reference==""?result.Str("id"):reference,"成功",
                  result.Str("status")!=""?result.Str("status"):result.Str("id"));
            await tx.CommitAsync();
            return result;
        }
        catch(Exception ex) when(ex is Rule or PostgresException or FormatException or OverflowException)
        {
            await tx.RollbackAsync();
            var error=ex as Rule ?? new Rule("字段或业务约束冲突，请核对来源单据",409);
            await Log(db,client,"ERP",action,authorized?reference:"","拒绝",error.Message[..Math.Min(200,error.Message.Length)]);
            throw error;
        }
    }

    public Task<JsonObject> Submit(string code,string bearer,ErpSubmission request)
    {
        var reference=request.Reference?.Trim()??"";
        var valid=reference.Length is >=1 and <=96 && !reference.Any(char.IsControl);
        var topic=request.Topic??"";
        return Call(code,bearer,ErpPolicy.Inbound.Contains(topic)?topic:"submit",valid?reference:"",
            async (db,conn,client)=>{
                if(!client["scopes"]!.AsArray().Any(x=>x!.ToString()==topic) || !ErpPolicy.Inbound.Contains(topic))
                    throw AccessProfile.Denied();
                if(!valid)throw new Rule("来源单号不能为空，最长 96 字");
                var payload=ErpImport.Normalize(client.Str("adapter"),request);
                var digest=Digest(payload.ToJsonString());
                var args=new{code,topic,reference};
                await db.Exec("select pg_advisory_xact_lock(hashtextextended(@code||':'||@topic||':'||@reference,37))",args);
                var previous=await db.One("""
                    select body_hash,result from erp_receipts where client=@code and topic=@topic and reference=@reference
                    """,args);
                if(previous!=null){
                    if(previous.Str("body_hash")!=digest)throw new Rule("来源单号已用且内容不一致，请先核对原单",409);
                    return previous["result"]!.AsObject();
                }
                var receipt=await ErpImport.Execute(new CommandSession(db,routes,conn),inputs,code,reference,topic,payload);
                await db.Exec("""
                    insert into erp_receipts(client,topic,reference,body_hash,operation,result)
                    values(@code,@topic,@reference,@digest,@operation,@result::jsonb)
                    """,new{code,topic,reference,digest,operation=receipt.Str("id"),result=receipt.ToJsonString()});
                return receipt;
            });
    }

    public Task<JsonObject> Claim(string code,string bearer)=>Call(code,bearer,"claim","",
        (db,_,client)=>client.Flag("push") || !client["scopes"]!.AsArray().Any(v=>ErpPolicy.Outbound.Contains(v!.ToString()))
            ? throw AccessProfile.Denied():ErpDelivery.Claim(db,code,false));
    public Task<JsonObject> Confirm(string code,string bearer,ErpAck receipt)=>Call(code,bearer,"ack",receipt.Id.ToString(),
        (db,_,client)=>client.Flag("push") || !client["scopes"]!.AsArray().Any(v=>ErpPolicy.Outbound.Contains(v!.ToString()))
            ? throw AccessProfile.Denied():ErpDelivery.Confirm(db,code,receipt));

    public async Task<JsonObject> Retry(Staff staff,ErpRetry request)
    {
        Admin(staff);
        var note=Reason(request.Note);
        await using var conn=await source.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        var db=new Db(conn);
        var client=await db.Scalar("""
            update erp_messages m set status='待发送',lease=null,reason='',attempts=0,
              revision=revision+1,due=now(),changed=now()
            where id=@id and revision=@revision and status in ('有差异','待处理','待重试')
              and exists(select 1 from erp_clients where code=m.client and enabled)
            returning client
            """,new{request.Id,request.Revision});
        if(client=="")throw new Rule("连接已停用或任务状态已变化",409);
        await Log(db,client,staff.Login,"retry",request.Id.ToString(),"重新排队",note);
        await tx.CommitAsync();
        return new(){["id"]=request.Id.ToString()};
    }
}
