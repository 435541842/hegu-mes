namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

static class StorageGateway
{
    sealed record Binding(string Warehouse,string Channel,string Digest);
    static bool Bound(string warehouse,string channel,byte[]? hash)
    {
        var config=Environment.GetEnvironmentVariable("MES_WMS_GATEWAYS");
        if(string.IsNullOrWhiteSpace(config) || string.IsNullOrWhiteSpace(warehouse) ||
            channel is not ("RFID" or "电子标签" or "AGV"))return false;
        try
        {
            var bindings=JsonSerializer.Deserialize<Binding[]>(config,JsonSerializerOptions.Web);
            return bindings?.Any(x=>x!=null && x.Warehouse==warehouse && x.Channel==channel &&
                x.Digest?.Length==64 && x.Digest.All(Uri.IsHexDigit) &&
                (hash==null || CryptographicOperations.FixedTimeEquals(hash,Convert.FromHexString(x.Digest))))==true;
        }
        catch(Exception ex) when(ex is JsonException or FormatException){return false;}
    }

    public static bool Configured(string warehouse,string channel)=>Bound(warehouse,channel,null);

    // Only instructions and device receipts cross this boundary, never a stock mutation.
    public static async Task<object> Exchange(NpgsqlDataSource source,GatewayRequest r,string authorization,CancellationToken ct)
    {
        if(authorization.Length!=71 || !authorization.StartsWith("Bearer ",StringComparison.Ordinal) ||
           !Bound(r.Warehouse,r.Channel,SHA256.HashData(Encoding.UTF8.GetBytes(authorization[7..]))))throw new Rule("仓储网关凭据或通道无效",403);
        if(r.Claim==Guid.Empty || (r.Task==null)!=(!r.Success.HasValue) || r.Task?.Length>64 ||
           r.Observed?.Length>64 || r.Detail?.Length>200)throw new Rule("请核对请求编号和回报内容");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var args=new {r.Warehouse,r.Channel,r.Claim};
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@claim::text,320))",args);
        var task=await db.Scalar("select task from wh_steps where claim=@claim",args);
        if(task=="")
        {
            if(r.Task!=null)throw new Rule("请核对领取回执",409);
            task=await db.Scalar("""
                select t.task from wh_tasks t join wh_status j on j.task=t.task
                join storage_pallets p on p.code=t.pallet
                join storage_stock s on s.source=coalesce(p.lot,p.batch) and (p.lot is not null)=(s.kind='物料')
                where j.status='待领取' and j.warehouse=@warehouse and t.kind=@channel and s.blocked is null
                  and t.revision=p.revision and t.origin=p.bin and p.qty>=t.qty
                order by t.created,t.task limit 1 for update of t skip locked
                """,args);
            if(task=="" || await db.Exec("""
                insert into wh_steps(task,stage,claim)
                select task,'领取',@claim from wh_status where task=@task and status='待领取'
                """,new{task,r.Claim})!=1)return new {job=(object?)null};
        }
        else await db.Get("select task from wh_tasks where task=@task for update",new{task});
        var job=await db.Get("""
            select j.task,j.kind,j.pallet,j.origin,j.destination,j.qty,j.status,j.observed,j.success,j.detail,
              (s.source is null or s.blocked is not null) blocked
            from wh_status j join storage_pallets p on p.code=j.pallet
            left join storage_stock s on s.source=coalesce(p.lot,p.batch) and (p.lot is not null)=(s.kind='物料')
            where j.task=@task and j.warehouse=@warehouse and j.kind=@channel and j.claim=@claim
            """,new{task,r.Warehouse,r.Channel,r.Claim});
        if(r.Task!=null)
        {
            if(task!=r.Task)throw new Rule("回报任务与领取记录不符",409);
            var observed=r.Observed?.Trim()??"";
            var detail=r.Detail?.Trim()??"";
            if(r.Success==true && observed!=job.Str("pallet"))throw new Rule("回读托盘不匹配，请核实并回报失败");
            if(r.Success==false && detail=="")throw new Rule("请填写异常说明");
            if(job["success"]!=null)
            {
                if(job.Flag("success")!=r.Success || observed!=job.Str("observed") || detail!=job.Str("detail"))
                    throw new Rule("回报与已存结果冲突",409);
            }
            else
            {
                if(job.Str("status")!="执行中")throw new Rule("任务已关闭",409);
                await db.Exec("""
                    insert into wh_steps(task,stage,observed,success,detail) values(@task,'回报',@observed,@success,@detail)
                    """,new{task,observed,r.Success,detail});
            }
            await tx.CommitAsync(ct);
            return new {task,accepted=true};
        }
        job["executable"]=job.Str("status")=="执行中" && !job.Flag("blocked");
        await tx.CommitAsync(ct);
        return new {job};
    }
}
