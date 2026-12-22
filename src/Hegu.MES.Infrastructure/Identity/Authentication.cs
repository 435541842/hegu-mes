namespace Hegu.MES.Infrastructure;

using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using OtpNet;

sealed partial class Accounts
{
    readonly IDataProtector factors = protection.CreateProtector("hegu-mes.totp.v1");

    static async Task Log(Db db, string login, bool onsite, string outcome) =>
        await db.Exec("insert into access_log(login,onsite,outcome) values(@login,@onsite,@outcome)",
            new { login, onsite, outcome });

    public async Task LogCompanyFailure(bool onsite, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        await Log(new Db(conn,ct),"单点登录",onsite,"企业身份验证失败");
    }

    public async Task<string?> Ticket(string login, bool onsite, CancellationToken ct)
    {
        await using var conn = await source.OpenConnectionAsync(ct);
        var db = new Db(conn,ct);
        var value = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await db.Exec("delete from identity_tickets where expires<=now()");
        var issued = await db.Exec("""
            insert into identity_tickets(digest,login,revision,onsite,expires)
            select @digest,login,revision,@onsite,now()+interval '2 minutes' from users
            where login=@login and enabled
            """,new { digest=Terminals.Hash(value),login,onsite });
        return issued == 1 ? value : null;
    }

    static async Task<Staff?> Redeem(Db db, string token, bool onsite)
    {
        if (token.Length != 64) return null;
        var value = await db.Scalar("""
            with ticket as (
              delete from identity_tickets where digest=@digest and expires>now() and onsite=@onsite returning *
            )
            select to_jsonb(u)::text from users u join ticket t using(login,revision)
             where u.enabled and (u.retry_after is null or u.retry_after<=now()) for update of u
            """,new { digest=Terminals.Hash(token), onsite });
        var row = value=="" ? null : JsonNode.Parse(value)!.AsObject();
        return row == null ? null : new(row.Str("login"),row.Str("role_key"),row.Str("full_name"),
            row.Str("revision"),row.Flag("emergency"));
    }

    static Task<JsonObject?> Factor(Db db, string login) => db.One("""
        select *,coalesce(retry_after>clock_timestamp(),false) locked,
            coalesce(pending_until>clock_timestamp(),false) pending,
            floor(extract(epoch from clock_timestamp()))::bigint seconds
          from identity_factors where login=@login for update
        """, new { login });

    async Task<bool> VerifyCode(Db db, string login, JsonObject factor, string? code, bool setup=false)
    {
        if (factor.Flag("locked")) return false;
        var key = factor.Str(setup ? "pending_key" : "protected_key");
        if (key.Length == 0) return false;
        var raw = factors.CreateProtector(login).Unprotect(Convert.FromBase64String(key));
        try
        {
            var time = DateTimeOffset.FromUnixTimeSeconds(long.Parse(factor.Str("seconds"))).UtcDateTime;
            if (code is { Length: 6 } && code.All(char.IsAsciiDigit) &&
                new Totp(raw).VerifyTotp(time,code,out var step,new VerificationWindow(1,1)) &&
                (setup || step > long.Parse(factor.Str("last_step"))))
            {
                await db.Exec("update identity_factors set last_step=@step,attempts=0,retry_after=null where login=@login",
                    new { step,login });
                return true;
            }
        }
        finally { CryptographicOperations.ZeroMemory(raw); }
        await db.Exec("""
            update identity_factors f set
              attempts=case when f.attempts+1>=p.attempts then 0 else f.attempts+1 end,
              retry_after=case when f.attempts+1>=p.attempts then now()+p.lock_minutes*interval '1 minute' end
            from access_policy p where f.login=@login
            """,new { login });
        return false;
    }

    public async Task<Staff> Authenticate(LoginRequest body, bool onsite, string ticket)
    {
        await using var conn = await source.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        var policy = await db.Get("select * from identity_policy for share");
        var staff = body.Sso ? await Redeem(db,ticket,onsite) : await People.Authenticate(db,body,demo);
        var login = staff?.Login ?? (body.Sso ? "单点登录" : body.Login.Trim().ToLowerInvariant());
        if (staff == null && !body.Sso && !People.Roles.ContainsKey(login) && !System.Text.RegularExpressions.Regex.IsMatch(login, @"\A[a-z0-9][a-z0-9._-]{2,31}\z"))
            login = "无效账号";
        var factor = staff is { IsDemo:false } ? await Factor(db,login) : null;
        var bound = factor?.Str("protected_key").Length > 0;
        var required = staff is { IsDemo:false } &&
            ((staff.Role=="admin" && policy.Flag("admin_required")) || (!onsite && policy.Flag("remote_required")));
        if (staff == null || (!bound && required) || (bound && !await VerifyCode(db,login,factor!,body.Code)))
        {
            await Log(db,login,onsite,staff == null ? (body.Sso ? "单点登录失败" : "登录失败")
                : bound ? "动态验证失败" : "未绑定动态验证");
            await tx.CommitAsync();
            if (staff != null && !bound) throw new Rule("请先在厂内绑定验证器，管理员请联系安全负责人",403);
            if (staff != null) throw new Rule("请输入未使用的动态验证码，连续失败请稍后再试",401);
            throw new Rule(body.Sso ? "单点登录已失效，请重新认证" : "账号、密码或启用状态有误。连续失败请稍后再试",401);
        }
        staff = staff with { SessionId=Guid.NewGuid() };
        var method = body.Sso ? "oidc" : staff.IsDemo ? "demo" : "password";
        await db.Exec("""
            insert into access_sessions(id,login,onsite,revision,expires,method,factor_verified)
            values(@id,@login,@onsite,@version,now()+interval '10 hours',@method,@bound)
            """,new { id=staff.SessionId, login,onsite,version=staff.Version,method,bound });
        await Log(db,login,onsite,(body.Sso ? "单点登录成功" : "登录成功")+(bound ? " · 动态验证" : ""));
        await tx.CommitAsync();
        return staff;
    }

    public async Task RequireRecent(Staff staff, bool onsite, CancellationToken ct)
    {
        if (staff.IsDemo) return;
        await using var conn = await source.OpenConnectionAsync(ct);
        var db = new Db(conn,ct);
        var session = await db.One("""
            select factor_verified,coalesce(step_until>clock_timestamp(),false) recent
              from access_sessions where id=@id and login=@login and onsite=@onsite and ended is null
            """,new { id=staff.SessionId,login=staff.Login,onsite });
        if (session == null) throw new Rule("请重新登录",401);
        if (session.Flag("factor_verified") && !session.Flag("recent"))
            throw new Rule("敏感操作需要再次验证身份",428);
    }
}
