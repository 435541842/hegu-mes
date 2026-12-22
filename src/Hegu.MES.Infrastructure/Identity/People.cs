namespace Hegu.MES.Infrastructure;

using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

static class People
{
    // Queued imports and exports can outlive the initiating browser session.
    public static Task<bool> ValidAccount(this Staff staff, Db db, bool demo, bool write = false)
    {
        if (staff.IsDemo) return Task.FromResult(demo);
        return db.Exists("select 1 from users where login=@login and role_key=@role and enabled and revision::text=@version" + (write ? " for share" : ""),
            new { login = staff.Login, role = staff.Role, version = staff.Version });
    }
    public static async Task<bool> Valid(this Staff staff, Db db, bool demo, bool write = false)
    {
        if (!await staff.ValidAccount(db, demo, write)) return false;
        var args = new { login = staff.Login, version = staff.Version, sid = staff.SessionId };
        return await db.Exists("select 1 from access_sessions where id=@sid and login=@login and revision=@version and ended is null and expires>clock_timestamp() and (select idle_minutes=0 or seen>clock_timestamp()-idle_minutes*interval '1 minute' from identity_policy)" + (write ? " for share" : ""), args);
    }
    public static readonly Dictionary<string, string> Roles = new()
    {
        ["admin"] = "管理员",
        ["leader"] = "生产主管",
        ["operator"] = "产线线长",
        ["worker"] = "工位操作员",
        ["warehouse"] = "仓管员",
        ["qc"] = "质检员",
        ["viewer"] = "厂长"
    };
    static readonly PasswordHasher<string> Hasher = new();

    public static async Task<Staff?> Authenticate(Db db, LoginRequest p, bool demo)
    {
        var login = p.Login.Trim().ToLowerInvariant();
        if (demo && Roles.TryGetValue(login, out var name)) return new(login, login, name, "demo", false);
        var row = await db.One("""
          select * from users where login=@login and enabled
          and (retry_after is null or retry_after<=now()) for update
          """, new { login });
        if (row == null) return null;
        var password = p.Password ?? "";
        if (password.Length > 200 || Hasher.VerifyHashedPassword(login, row.Str("hash"), password) == PasswordVerificationResult.Failed)
        {
            await db.Exec("""
              update users set failures=case when failures+1>=p.attempts then 0 else failures+1 end,
              retry_after=case when failures+1>=p.attempts then now()+p.lock_minutes*interval '1 minute' end from access_policy p where login=@login
              """, new { login });
            return null;
        }
        await db.Exec("update users set failures=0,retry_after=null where login=@login", new { login });
        return new(login, row.Str("role_key"), row.Str("full_name"), row.Str("revision"), row.Flag("emergency"));
    }

    // Raw secrets and password-derived command hashes must never enter the business event stream.
    public static async Task Manage(Db db, Staff staff, JsonObject p, bool custom = false)
    {
        if (staff.Role != "admin") throw new Rule("仅管理员可管理账号", 403);
        var login = p.Need("login").ToLowerInvariant();
        AccountPolicy.CheckLogin(login, staff.Login, Roles.ContainsKey(login));
        var create = p.Str("revision") == "";
        var role = p.Need("roleKey");
        string? title = "自定义角色";
        if (custom) role = "custom";
        else if (!Roles.TryGetValue(role, out title)) throw new Rule("岗位无效");
        var name = p.Need("fullName");
        if (name.Length > 40) throw new Rule("姓名最长 40 字");
        if (p.Str("enabled").ToLowerInvariant() is not ("true" or "false")) throw new Rule("请选择账号状态");
        var enabled = p.Flag("enabled");
        if (role=="admin" && enabled)
        {
            // Serialize promotion with both policy activation and factor reset.
            var policy = await db.Get("select admin_required from identity_policy for share");
            if (policy.Flag("admin_required"))
            {
                if (!create) await db.Get("select login from users where login=@login for update",new {login});
                if (create || !await db.Exists("select 1 from identity_factors where login=@login and protected_key is not null",new {login}))
                    throw new Rule("请先使用普通岗位完成验证器绑定，再授予管理员权限",409);
            }
        }
        var emergency = AccountPolicy.Emergency(custom ? "leader" : role, p.Flag("emergency"));
        var secret = p["password"]?.ToString() ?? "";
        if (create || secret != "")
        {
            var policy = await db.Get("select * from access_policy where id=1 for share");
            if (secret.Trim().Length < policy.Int("minimum") || secret.Length > 200) throw new Rule($"密码长度应为 {policy.Int("minimum")} 至 200 位");
            if (policy.Flag("mixed") && !(secret.Any(char.IsLetter) && secret.Any(char.IsDigit) && secret.Any(x => char.IsPunctuation(x) || char.IsSymbol(x)))) throw new Rule("密码需包含字母、数字和符号");
        }
        string? hash = secret == "" ? null : Hasher.HashPassword(login, secret);
        var reason = p.Need("note");
        var before = "";
        if (create)
        {
            await db.Exec("""
              insert into users(login,role,hash,full_name,role_key,enabled,emergency)
              values(@login,@title,@hash,@name,@role,@enabled,@emergency)
              """, new { login, title, hash, name, role, enabled, emergency });
        }
        else
        {
            var revision = p.Int("revision");
            var old = await db.Get("select role,enabled,emergency,role_key from users where login=@login and revision=@revision for update", new { login, revision });
            if (!custom && old.Str("role_key") == "custom") throw new Rule("请从系统管理维护自定义账号", 409);
            if (custom && old.Str("role_key") == "admin") throw new Rule("管理员不能直接转为自定义账号", 403);
            before = old.Str("role") + (old.Flag("emergency") ? "（授权）" : "") + " → ";
            await db.Exec("""
              update users set full_name=@name,role=@title,role_key=@role,enabled=@enabled,emergency=@emergency,
              hash=coalesce(@hash,hash),revision=revision+1,failures=0,retry_after=null where login=@login
              """, new { login, name, title, role, enabled, emergency, hash });
            await db.Exec("update access_sessions set ended=now() where login=@login and ended is null", new { login });
            if (custom || AccountPolicy.ShouldBlockGrants(enabled, old.Str("role_key"), role, hash != null))
                await db.Exec("update grants set blocked=true where active and owner_login=@login", new { login });
        }
        var note = $"{login} · {name} · {before}{title} · {(enabled ? "启用" : "停用")} · {(emergency ? "有应急权限" : "无应急权限")}{(!create && hash != null ? " · 重置密码" : "")} · {reason}";
        await Audit(db, staff, create ? "newUser" : "editUser", note);
    }

    public static async Task Audit(Db db, Staff staff, string action, string note) => await db.Exec("""
      insert into events(id,actor,full_name,action,device,note) values(@id,@actor,@name,@action,'管理台',@note)
      """, new { id = Guid.NewGuid().ToString(), actor = staff.Login, name = staff.Name, action, note });
}
