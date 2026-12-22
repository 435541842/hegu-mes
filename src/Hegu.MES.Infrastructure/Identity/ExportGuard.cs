namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;

static class ExportGuard
{
    // The fingerprint is calculated from the actual server-side resource, never from a client-provided hash.
    public static async Task<JsonObject> Check(Db db,Staff staff,string subject,string resource,bool apply,bool probe=false)
    {
        await Governance.Actor(db,staff);
        var fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            staff.Role+"|"+subject+"|"+resource)));
        var args=new{staff.Login,staff.Version,subject,fingerprint};
        var enabled=await db.Exists("select 1 from audit_policy where approval for share");
        if(enabled)
        {
            await db.Exec("select pg_advisory_xact_lock(hashtextextended(@fingerprint,0))",args);
            var row=await db.One("""
                select state,id,reviewed>now()-interval '15 minutes' as valid from export_permits
                where actor=@login and actor_version=@version and fingerprint=@fingerprint
                  and requested>now()-interval '24 hours' order by requested desc limit 1
                """,args);
            if(row?.Str("state")=="待审批")
                return new JsonObject {["approval"]="已提交审批，请等待其他管理员处理",["ticket"]=row["id"]!.DeepClone()};
            if(row?.Str("state")!="已批准" || !row.Flag("valid"))
            {
                if(!apply)return new JsonObject {["approval"]=row?.Str("state")=="已驳回"?"上次申请已驳回，是否重新申请？":"本厂要求导出审批，是否提交申请？",["ask"]=true};
                await db.Exec("""
                    update export_permits set state='已过期' where actor=@login and actor_version=@version
                      and fingerprint=@fingerprint and state='待审批' and requested<=now()-interval '24 hours'
                    """,args);
                var ticket=await db.Scalar("""
                    insert into export_permits(actor,actor_version,subject,fingerprint)
                    values(@login,@version,audit_mask(@subject),@fingerprint) returning id::text
                    """,args);
                return new JsonObject {["approval"]="已提交审批，请等待其他管理员处理",["ticket"]=ticket};
            }
        }
        if(probe)return new JsonObject {["ready"]=true};
        var mark=await db.Scalar("""
            insert into audit_trail(actor,kind,subject,target)
            values(@login,'导出',audit_mask(@subject),left(@fingerprint,16))
            returning '内部资料 · '||actor||' · '||to_char(at at time zone 'Asia/Shanghai','YYYY-MM-DD HH24:MI')||' · #'||id
            """,args);
        return new JsonObject {["watermark"]=mark};
    }

    public static async Task<JsonObject> Page(NpgsqlDataSource source,bool demo,Staff staff,AuditPage page,bool apply,CancellationToken ct)
    {
        if(page.Ids is not {Length:>=1 and <=250} || page.Ids.Any(s=>s is not {Length:>0 and <=200}) ||
           page.Ids.Distinct().Count()!=page.Ids.Length)throw new Rule("请重新查询操作流水");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        if(!await staff.Valid(db,demo,true))throw AccessProfile.Denied();
        if(staff.Role=="custom")
        {
            var access=await ScopedAccess.Load(db,staff);
            if(!WorkspaceMenu.Visible("logs",staff.Role,access,DateTimeOffset.UtcNow))throw AccessProfile.Denied();
            access.Authorize("exportTask",DateTimeOffset.UtcNow);
        }
        else if(!GovernancePolicy.FixedExporter(staff.Role))throw AccessProfile.Denied();
        var count=await db.Scalar("select count(*) from events where id=any(@ids)",new{page.Ids});
        if(count!=page.Ids.Length.ToString())throw new Rule("流水不完整，请重新查询",409);
        var result=await Check(db,staff,"操作流水 CSV · "+count+" 条",System.Text.Json.JsonSerializer.Serialize(page.Ids.Order(StringComparer.Ordinal)),apply);
        await tx.CommitAsync(ct);
        return result;
    }
}
