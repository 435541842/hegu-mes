namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class AccessAdmin(NpgsqlDataSource pool, bool demo)
{
    static void Admin(Staff staff)
    {
        if (staff.Role != "admin") throw new Rule("仅管理员可维护权限", 403);
    }
    public async Task<object> Read(Staff staff)
    {
        Admin(staff);
        await using var conn = await pool.OpenConnectionAsync();
        var data = await new Db(conn).Get("""
          select (select json_agg(u order by name) from access_units u) units,
          (select json_agg(p order by name) from access_posts p) posts,
          (select json_agg(r order by name) from access_roles r) roles,
          (select json_agg(a order by login) from access_assignments a) assignments,
          (select json_agg(u order by login) from (select login,full_name,enabled,role_key,revision,emergency,unit_id,post_id,retry_after from users) u) users,
          (select json_agg(s order by seen desc) from (select *,id=@sid as current from identity_active_sessions
             order by seen desc limit 500) s) sessions,
          (select to_jsonb(p) from access_policy p) policy,
          (select json_agg(x) from (select * from access_log order by id desc limit 100) x) logins,
          (select json_agg(x) from (select at,actor,action,note from events
            where action in ('newUser','editUser','accessChange') order by at desc limit 100) x) changes
          """, new { sid = staff.SessionId });
        return new { data, menus = AccessPolicy.Menus, globalMenus = AccessPolicy.Global, rules = AccessPolicy.Rules };
    }

    static Guid Key(string text) => Guid.TryParse(text, out var id) ? id : throw new Rule("请检查记录编号");
    static T[] Values<T>(JsonObject body, string field)
    {
        try
        {
            var values = body[field]?.Deserialize<T[]>();
            if (values == null || values.Length > 500 || values.Any(v => v == null)) throw new Rule("请选择有效范围");
            return values.Distinct().ToArray();
        }
        catch (JsonException) { throw new Rule("请检查范围格式"); }
    }
    static void Check(int result)
    {
        if (result != 1) throw new Rule("记录已变化，请刷新后重试", 409);
    }

    public async Task<Guid> Save(Staff staff, JsonObject body)
    {
        Admin(staff);
        await using var conn = await pool.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var db = new Db(conn);
        await db.Exec("select pg_advisory_xact_lock(44477900719)");
        if (!await staff.Valid(db, demo, true)) throw new Rule("请重新登录", 401);
        await Governance.Actor(db,staff);
        var kind = body.Need("kind");
        var reason = body.Need("note");
        var create = kind is "policy" or "member" or "disconnect" || body.Str("id") == "";
        var id = create ? Guid.NewGuid() : Key(body.Need("id"));
        var rev = create ? 0 : body.Int("revision");
        var name = body.Str("name");
        if (kind is "unit" or "post" or "role" && name.Length is < 1 or > 60) throw new Rule("名称限 1 至 60 字");
        string message;
        switch (kind)
        {
            case "unit":
                {
                    var lines = Values<int>(body, "lines");
                    var zones = Values<string>(body, "zones");
                    if (zones.Any(z => z is not ("原料库" or "冷库" or "包材库")) ||
                       await db.Exists("select 1 from unnest(@lines::int[]) i where not exists(select 1 from lines where id=i)", new { lines }))
                        throw new Rule("产线或仓区无效");
                    Guid? parent = body.Str("parent") == "" ? null : Key(body.Str("parent"));
                    if (parent != null && await db.Exists("""
                  with recursive chain as (select id,parent from access_units where id=@parent union
                    select u.id,u.parent from access_units u join chain c on u.id=c.parent)
                  select 1 from chain where id=@id
                  """, new { id, parent })) throw new Rule("部门不允许循环隶属");
                    Check(await db.Exec(create ?
                      "insert into access_units(id,name,parent,lines,zones) values(@id,@name,@parent,@lines,@zones)" :
                      "update access_units set name=@name,parent=@parent,lines=@lines,zones=@zones,revision=revision+1 where id=@id and revision=@rev",
                      new { id, name, parent, lines, zones, rev }));
                    message = $"部门 {name} · 产线 {string.Join(",", lines)} · 仓区 {string.Join(",", zones)}";
                    break;
                }
            case "post":
                {
                    var supervisor = body.Flag("supervisor");
                    Check(await db.Exec(create ? "insert into access_posts(id,name,supervisor) values(@id,@name,@supervisor)" :
                        "update access_posts set name=@name,supervisor=@supervisor,revision=revision+1 where id=@id and revision=@rev", new { id, name, supervisor, rev }));
                    message = $"岗位 {name} · 主管 {supervisor}";
                    break;
                }
            case "role":
                {
                    var template = body.Need("template");
                    var menus = Values<string>(body, "menus");
                    var actions = Values<string>(body, "actions");
                    var enabled = body.Flag("enabled");
                    AccessPolicy.Validate(template, menus, actions);
                    Check(await db.Exec(create ?
                      "insert into access_roles(id,name,template,menus,actions,enabled) values(@id,@name,@template,@menus,@actions,@enabled)" :
                      "update access_roles set name=@name,template=@template,menus=@menus,actions=@actions,enabled=@enabled,revision=revision+1 where id=@id and revision=@rev",
                      new { id, name, template, menus, actions, enabled, rev }));
                    message = $"角色 {name} · {template} · 启用 {enabled} · {string.Join(",", menus)} · {string.Join(",", actions)}";
                    break;
                }
            case "member":
                {
                    var unit = Key(body.Need("unit"));
                    var post = Key(body.Need("post"));
                    var login = body.Need("login").ToLowerInvariant();
                    var list = body["assignments"] as JsonArray ?? throw new Rule("请设置角色列表");
                    if (list.Count > 100) throw new Rule("单账号最多关联 100 个角色");
                    if (body.Flag("emergency") && !await db.Exists("select 1 from access_posts where id=@post and supervisor", new { post }))
                        throw new Rule("仅主管岗位可授予应急权限");
                    body["roleKey"] = "custom";
                    await People.Manage(db, staff, body, true);
                    await db.Exec("update users set unit_id=@unit,post_id=@post where login=@login; delete from access_assignments where login=@login", new { unit, post, login });
                    var descriptions = new List<string>();
                    foreach (var entry in list)
                    {
                        var a = entry as JsonObject ?? throw new Rule("角色格式无效");
                        var role = Key(a.Need("role"));
                        DateTimeOffset? until = null;
                        if (a.Str("until") != "")
                        {
                            if (!DateTimeOffset.TryParse(a.Str("until"), out var date) || date <= DateTimeOffset.UtcNow)
                                throw new Rule("临时授权截止时间必须晚于当前时间");
                            until = date.ToUniversalTime();
                        }
                        var title = await db.Scalar("select name from access_roles where id=@role", new { role });
                        if (title == "") throw new Rule("角色不存在");
                        descriptions.Add(title + (until == null ? "" : $" 至 {until:O}"));
                        await db.Exec("insert into access_assignments(login,role_id,until_at) values(@login,@role,@until)", new { login, role, until });
                    }
                    message = $"成员 {login} · 部门 {unit} · 岗位 {post} · {string.Join("、", descriptions)}";
                    break;
                }
            case "disconnect":
                {
                    var sid = Key(body.Need("session"));
                    if (sid == staff.SessionId) throw new Rule("请使用退出按钮结束当前会话");
                    var user = await db.Scalar("update access_sessions set ended=now() where id=@sid and ended is null returning login", new { sid });
                    if (user == "") throw new Rule("会话已失效", 409);
                    await db.Exec("update grants set blocked=true where active and owner_login=@user", new { user });
                    message = "强制下线 " + user;
                    break;
                }
            case "policy":
                {
                    var minimum = body.Int("minimum"); var attempts = body.Int("attempts");
                    var minutes = body.Int("lock_minutes"); var mixed = body.Flag("mixed");
                    if (minimum is < 12 or > 64 || attempts is < 3 or > 10 || minutes is < 1 or > 120) throw new Rule("长度 12 至 64，次数 3 至 10，锁定 1 至 120 分钟");
                    Check(await db.Exec("update access_policy set minimum=@minimum,attempts=@attempts,lock_minutes=@minutes,mixed=@mixed,revision=revision+1 where revision=@version",
                        new { minimum, attempts, minutes, mixed, version = body.Int("revision") }));
                    message = $"密码至少 {minimum} 位 · 混合字符 {mixed} · 失败 {attempts} 次锁定 {minutes} 分钟";
                    break;
                }
            default: throw new Rule("未知的权限操作");
        }
        if (!create && kind is "unit" or "post" or "role")
        {
            await db.Exec("""
              with affected as (
                update users u set revision=revision+1,
                  emergency=emergency and exists(select 1 from access_posts p where p.id=u.post_id and p.supervisor)
                where u.role_key='custom' and (unit_id=@id or post_id=@id or
                  exists(select 1 from access_assignments a where a.login=u.login and a.role_id=@id))
                returning login
              ), revoked as (update access_sessions set ended=now() where ended is null and login in (select login from affected))
              update grants set blocked=true where active and owner_login in (select login from affected)
              """, new { id });
        }
        await People.Audit(db, staff, "accessChange", message + " · " + reason);
        await tx.CommitAsync();
        return id;
    }
}
