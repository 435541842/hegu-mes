namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed partial class FreezeDesk
{
    sealed record Rights(bool Feed,bool Lead,bool Quality,int[]? Lines,string[]? Zones)
    {
        public bool All => Lines==null;
        public bool Includes(JsonObject task) => All ||
            (Lines!.Contains(task.Int("line")) && Zones!.Contains(task.Str("zone")));
    }

    static async Task<Rights> Scope(Db db,Staff staff)
    {
        if(staff.Role=="custom")
        {
            var profile=await ScopedAccess.Load(db,staff);
            bool May(string action)
            {
                try { profile.Authorize(action,DateTimeOffset.UtcNow); return true; }
                catch(Rule) { return false; }
            }
            return new(May("feed"),May("reconcile"),May("freeze"),profile.Lines,profile.Zones);
        }
        var lead=staff.Role=="admin" || staff.Role=="leader" && (staff.IsDemo
            ? await db.Exists("select 1 from settings where supervisor_enabled for share") : staff.Emergency);
        return new(staff.Role is "admin" or "leader" or "operator" or "worker",lead,staff.Role is "qc" or "admin",null,null);
    }

    async Task<Rights> Access(Db db,Staff staff,bool write)
    {
        if(!await staff.Valid(db,demo,write)) throw AccessProfile.Denied();
        var rights=await Scope(db,staff);
        if(!rights.Feed && !rights.Lead && !rights.Quality) throw AccessProfile.Denied();
        return rights;
    }

    async Task CheckTarget(Db db,string login,JsonObject row)
    {
        Staff target;
        if(demo && People.Roles.ContainsKey(login)) target=new(login,login,login,"demo",false);
        else
        {
            var user=await db.One("select role_key,revision,emergency from users where login=@login and enabled for share",new {login});
            if(user==null) throw AccessProfile.Denied();
            target=new(login,user.Str("role_key"),login,user.Str("revision"),user.Flag("emergency"));
        }
        var right=await Scope(db,target);
        if(!(right.Feed || right.Lead) || !right.Includes(row)) throw AccessProfile.Denied();
    }

    public async Task<object> Apply(Staff staff,TerminalIdentity terminal,FreezeAction input,CancellationToken ct)
    {
        if(input.Id==Guid.Empty || input.Ticket<=0 || input.Revision<=0 || input.Note?.Trim().Length is null or 0 or >200 ||
           input.Action is not ("sign" or "transfer" or "request" or "reject"))
            throw new Rule("请核对冻结单、动作、版本并填写现场记录（1 至 200 字）");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(ct);
        var db=new Db(conn);
        var rights=await Access(db,staff,true);
        var actor=staff.Login;
        var operation="act/"+input.Id;
        var fingerprint=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
        var args=new {input.Ticket,input.Task,actor,operation};
        await db.Exec("select pg_advisory_xact_lock(hashtextextended(@operation,530))",args);
        await db.Exec("select id from stop_orders where id=@ticket for update",args);
        var order=await db.Get("select s.*,l.zone from stop_progress s join lots l on l.code=s.lot where s.id=@ticket",args);
        var single=input.Action is "sign" or "transfer";
        var row=single ? await db.Get("""
            select t.*,l.zone from stop_tasks t join lots l on l.code=t.material_lot
            where t.ticket=@ticket and t.id=@task
            """,args) : new JsonObject();
        if(single && ((!rights.All && !rights.Zones!.Contains(order.Str("zone"))) || !rights.Includes(row!) || !(rights.Lead || (input.Action=="sign" && rights.Feed))))
            throw AccessProfile.Denied();
        if(!single && (input.Task!=0 || !(input.Action=="reject" ? rights.Quality : rights.Lead) ||
            (!rights.All && (!rights.Zones!.Contains(order.Str("zone")) ||
              await db.Exists("""
                select 1 from stop_tasks t join lots l on l.code=t.material_lot
                where ticket=@ticket and (not line=any(@lines) or not l.zone=any(@zones))
                """, new {input.Ticket,rights.Lines,rights.Zones}))))) throw AccessProfile.Denied();
        var previous=await db.One("select actor,fingerprint,revision from stop_events where operation=@operation",args);
        if(previous!=null)
        {
            if(previous.Str("actor")!=actor || previous.Str("fingerprint")!=fingerprint)
                throw new Rule("操作号已用于不同请求",409);
            return new {revision=previous.Int("revision")};
        }
        if(order.Str("released")!="" || order.Int("revision")!=input.Revision || row.Str("signed_at").Length>0)
            throw new Rule("签收记录已变更，请刷新后核对",409);
        var note=input.Note.Trim();
        string label;
        switch(input.Action)
        {
            case "sign":
                if(!rights.Lead)
                {
                    if(row.Str("owner_login")!="" && actor!=row.Str("owner_login")) throw AccessProfile.Denied();
                    if(input.Device!=row.Str("device") || !await db.Exists("""
                        select 1 where exists(select from terminals where line=@line and device=@device and active
                            and terminal=@browser and proof=@proof for share)
                        or (@demo and not exists(select from terminals where line=@line))
                        """,new {line=row.Int("line"),input.Device,terminal.Browser,terminal.Proof,demo}))
                        throw new Rule("请在对应产线已绑定设备签收",403);
                }
                await Escalate(db,input.Ticket);
                label=rights.Lead ? "主管现场见证停投" : "设备停投签收";
                await db.Exec("update stop_tasks set signed_by=@actor,signed_at=clock_timestamp() where id=@task",args);
                break;
            case "transfer":
                var target=input.Target?.Trim();
                if(string.IsNullOrEmpty(target) || target==row.Str("owner_login") || target==actor)
                    throw new Rule("请指定不同的接班账号");
                await CheckTarget(db,target,row);
                label="跨班交接";
                note=$"{(row.Str("owner_login")=="" ? "当班岗位" : row.Str("owner_login"))} → {target} · {note}";
                await db.Exec("update stop_tasks set owner_login=@target where id=@task",new {target,input.Task});
                break;
            case "request":
                Policy(order).CanRequest();
                label="申请解冻";
                await db.Exec("update stop_orders set applicant=@actor where id=@ticket",args);
                break;
            default:
                Policy(order).CanReview(actor);
                label="驳回解冻";
                await db.Exec("update stop_orders set applicant=null where id=@ticket",args);
                break;
        }
        var revision=input.Revision+1;
        await db.Exec("""
            update stop_orders set revision=@revision where id=@ticket;
            insert into stop_events(ticket,task,action,actor,note,operation,fingerprint,revision)
            values(@ticket,nullif(@task,0),@label,@actor,@note,@operation,@fingerprint,@revision);
            select pg_notify('hegu_change',current_schema())
            """,new {input.Ticket,input.Task,label,actor,note,operation,fingerprint,revision});
        await tx.CommitAsync(ct);
        return new {revision};
    }
}
