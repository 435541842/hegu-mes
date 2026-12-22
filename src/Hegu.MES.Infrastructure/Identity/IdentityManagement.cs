namespace Hegu.MES.Infrastructure;

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using OtpNet;

sealed partial class Accounts
{
    public async Task<JsonObject> Identity(Staff staff, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        return await new Db(conn,ct).Get("""
          select (select to_jsonb(p) from identity_policy p) policy,
            exists(select from identity_factors where login=@login and protected_key is not null) enrolled,
            (select json_agg(s order by seen desc) from (
              select id, id=@sid current_session, onsite, method, started, seen, expires, factor_verified,
                coalesce(step_until>clock_timestamp(),false) recent
              from identity_active_sessions where login=@login
              order by seen desc limit 100
            ) s) sessions,
            case when @admin then (select count(*) from users u where u.enabled and u.role_key='admin'
                and not exists(select from identity_factors f where f.login=u.login and f.protected_key is not null)) end missing_admins,
            (select json_agg(a order by id desc) from (
              select id,at,onsite,outcome from access_log where login=@login order by id desc limit 15
            ) a) history
          """,new { login=staff.Login,sid=staff.SessionId,admin=staff.Role=="admin" });
    }

    public async Task<object> ChangeIdentity(Staff staff, bool onsite, JsonObject body, string factory)
    {
        var mode = body.Need("mode");
        var login = staff.Login;
        var sid = staff.SessionId;
        if (mode is "policy" or "reset" && staff.Role!="admin") throw new Rule("仅限管理员",403);
        if (mode is not ("verify" or "revoke") && !onsite) throw new Rule("绑定与策略变更仅限厂内",403);
        if (staff.IsDemo && mode!="revoke") throw new Rule("演示身份不能修改正式认证设置",403);
        await using var conn = await source.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        var policy = await db.Get("select * from identity_policy " + (mode=="policy" ? "for update" : "for share"));
        if (!staff.IsDemo)
            await db.Get("select login from users where login=@login for update",new {login});
        if (!await staff.Valid(db,demo,true)) throw new Rule("请重新登录",401);
        var factor = await Factor(db,login);
        bool bound = factor?.Str("protected_key").Length > 0;
        var args = new { login,sid };
        var code = body.Str("code");
        object result = new { ok=true };
        string outcome;

        async Task Reject(string message)
        {
            await Log(db,login,onsite,"身份复核失败");
            await tx.CommitAsync();
            throw new Rule(message,403);
        }
        if (mode is "policy" or "reset")
        {
            if (!bound) throw new Rule("请先绑定管理员验证器",403);
            if (!await db.Exists("select 1 from access_sessions where id=@sid and factor_verified and step_until>clock_timestamp()",args))
                throw new Rule("请再次验证身份",428);
        }
        switch (mode)
        {
            case "begin":
            {
                if (!demo && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MES_KEY_DIR")))
                    throw new Rule("须先配置持久化密钥环及证书",409);
                if (bound) throw new Rule("已绑定，请先解除原验证器",409);
                var password = body["password"]?.ToString() ?? "";
                if (await People.Authenticate(db,new LoginRequest(login,password),false)==null)
                    await Reject("请核对当前账号密码或稍后再试");
                var raw = RandomNumberGenerator.GetBytes(20);
                try
                {
                    var key = Convert.ToBase64String(factors.CreateProtector(login).Protect(raw));
                    await db.Exec("""
                        insert into identity_factors(login,pending_sid,pending_key,pending_until)
                        values(@login,@sid,@key,now()+interval '5 minutes')
                        on conflict(login) do update set pending_sid=@sid,pending_key=@key,pending_until=excluded.pending_until
                        """,new { login,sid,key });
                    var issuer="禾谷 MES "+factory;
                    var secret=Base32Encoding.ToString(raw);
                    result=new { secret,uri="otpauth://totp/"+Uri.EscapeDataString(issuer)+":"+Uri.EscapeDataString(login)
                        +"?secret="+secret+"&issuer="+Uri.EscapeDataString(issuer)+"&digits=6&period=30" };
                }
                finally { CryptographicOperations.ZeroMemory(raw); }
                outcome="发起验证器绑定";
                break;
            }
            case "confirm":
                if (bound || factor==null || !factor.Flag("pending") || factor.Str("pending_sid")!=sid.ToString())
                    throw new Rule("绑定请求已过期或不属于本次登录",409);
                if (!await VerifyCode(db,login,factor,code,true)) await Reject("验证码错误或暂时锁定");
                await db.Exec("""
                    update identity_factors set protected_key=pending_key,enrolled=now(),
                      pending_key=null,pending_sid=null,pending_until=null where login=@login;
                    update access_sessions set ended=now() where login=@login and id<>@sid and ended is null;
                    update access_sessions set factor_verified=true,step_until=now()+interval '5 minutes' where id=@sid
                    """,args);
                outcome="已绑定验证器，其他会话失效";
                break;
            case "verify":
            case "disable":
                if (!bound) throw new Rule("请先绑定验证器",409);
                if (mode=="disable" && policy.Flag("admin_required") && staff.Role=="admin")
                    throw new Rule("当前强制管理员验证，不能解除绑定",409);
                if (!await VerifyCode(db,login,factor!,code)) await Reject("请使用新的动态验证码，连续失败请稍后再试");
                if (mode=="verify")
                {
                    await db.Exec("update access_sessions set step_until=now()+interval '5 minutes' where id=@sid",args);
                    outcome="敏感操作验证通过";
                }
                else
                {
                    await db.Exec("""
                        delete from identity_factors where login=@login;
                        update access_sessions set ended=now() where login=@login and id<>@sid and ended is null;
                        update access_sessions set factor_verified=false,step_until=null where id=@sid
                        """,args);
                    outcome="解除验证器，其他会话失效";
                }
                break;
            case "revoke":
                if (!Guid.TryParse(body.Str("id"),out var id) || id==sid ||
                    await db.Exec("update access_sessions set ended=now() where id=@id and login=@login and ended is null",new { id,login })!=1)
                    throw new Rule("请选择本账号的其他有效会话",409);
                outcome="撤销其他设备会话";
                break;
            case "policy":
            {
                var admin = body["admin"]?.GetValueKind()==System.Text.Json.JsonValueKind.True;
                var remote = body["remote"]?.GetValueKind()==System.Text.Json.JsonValueKind.True;
                if (!bool.TryParse(body["admin"]?.ToJsonString(),out _) || !bool.TryParse(body["remote"]?.ToJsonString(),out _))
                    throw new Rule("请确认两项强制范围");
                if (!int.TryParse(body.Str("idle"),out var minutes)) throw new Rule("请填写请求空闲分钟数");
                if (minutes!=0 && minutes is <5 or >600) throw new Rule("空闲分钟应为 0 或 5 至 600");
                if (admin && await db.Exists("""
                    select 1 from users u where enabled and role_key='admin' and not exists
                      (select 1 from identity_factors f where f.login=u.login and protected_key is not null)
                    """)) throw new Rule("请先完成所有已启用管理员的绑定",409);
                if (await db.Exec("""
                    update identity_policy set admin_required=@admin,remote_required=@remote,idle_minutes=@minutes,
                       revision=revision+1 where revision=@revision
                    """,new { admin,remote,minutes,revision=body.Int("revision") })!=1)
                    throw new Rule("安全策略已变化，请刷新",409);
                await db.Exec("""
                    update access_sessions s set ended=now() where ended is null and revision<>'demo' and (
                        (not factor_verified and ((@remote and not onsite) or (@admin and exists
                             (select 1 from users u where u.login=s.login and role_key='admin'))))
                        or (@previous>0 and seen<=clock_timestamp()-@previous*interval '1 minute')
                        or (@minutes>0 and seen<=clock_timestamp()-@minutes*interval '1 minute'))
                    """,new {admin,remote,minutes,previous=policy["idle_minutes"]!.GetValue<int>()});
                outcome=$"认证策略变更 · 管理员{(admin?"强制":"自愿")} · 远程{(remote?"强制":"自愿")} · 请求空闲 {minutes} 分钟";
                break;
            }
            case "reset":
            {
                var target=body.Need("login").ToLowerInvariant();
                if(target==login) throw new Rule("不能重置自己的验证器",403);
                var user=await db.Get("select role_key from users where login=@target for update",new {target});
                if(user.Str("role_key")=="admin" && policy.Flag("admin_required"))
                    throw new Rule("强制策略下请先安排受控的管理员恢复窗口",409);
                if(await db.Exec("delete from identity_factors where login=@target and protected_key is not null",new {target})!=1)
                    throw new Rule("未找到有效绑定",409);
                await db.Exec("""
                    update access_sessions set ended=now() where login=@target and ended is null;
                    delete from identity_tickets where login=@target
                    """,new {target});
                await Log(db,target,onsite,"验证器已由管理员重置，所有会话失效");
                outcome="重置验证器 · "+target;
                break;
            }
            default: throw new Rule("未知认证操作");
        }
        if (mode is "policy" or "reset")
        {
            var note=body.Need("note");
            if (note.Length>180) throw new Rule("原因最长 180 字");
            await People.Audit(db,staff,"accessChange",outcome+" · "+note);
        }
        await Log(db,login,onsite,outcome);
        await tx.CommitAsync();
        return result;
    }
}
