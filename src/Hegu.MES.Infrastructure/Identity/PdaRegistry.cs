namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

sealed class PdaRegistry(NpgsqlDataSource source,string home) : IPda
{
    // The caller can name a registered factory, never a PostgreSQL schema.
    async Task<string> Resolve(Db db,Staff actor,string site)
    {
        if(actor.Role!="admin") throw AccessProfile.Denied();
        if(site==home) return await db.Scalar("select quote_ident(current_schema())");
        if(home!="MAIN") throw AccessProfile.Denied();
        var schema=await db.Scalar("select quote_ident(space) from group_nodes where code=@site and space is not null",new{site});
        if(schema=="") throw AccessProfile.Denied();
        return schema;
    }

    public async Task<JsonObject> List(Staff actor,string site,string search,int page)
    {
        if(page is <0 or >100000 || search.Length>80) throw new Rule("请核对分页与查询内容");
        await using var conn=await source.OpenConnectionAsync();
        var db=new Db(conn);
        var schema=await Resolve(db,actor,site);
        return await db.Get($"""
            with fleet as (
              select d.code,d.name,d.model,d.version,d.minimum,d.last_seen,d.last_login,d.revision,d.expires,
                case when d.disabled then '已停用' when d.proof is null then
                     case when d.expires>now() then '待激活' else '已过期' end
                     when d.version<d.minimum then '需升级'
                     when d.last_seen>now()-interval '90 seconds' then '在线' else '离线' end status,
                t.line,t.device,
                (select count(*) from {schema}.grants g where g.active and g.terminal=d.terminal::text) grants,
                (select json_agg(h order by revision desc) from
                  (select * from {schema}.pda_history h where h.code=d.code order by revision desc limit 10) h) history
              from {schema}.pda_devices d left join {schema}.terminals t on t.terminal=d.terminal::text and t.active
              where strpos(lower(concat_ws(' ',d.code,d.name,d.model,d.last_login)),lower(@search))>0
              order by d.code offset @skip limit 31)
            select (select json_agg(s) from
              (select site code,name from group_identity union all
               select code,name from group_nodes where @home='MAIN' and space is not null and code<>@home order by code) s) sites,
              coalesce((select json_agg(f order by code) from (select * from fleet order by code limit 30) f),'[]') devices,
              (select count(*)>30 from fleet) more
            """,new {home,search=search.Trim(),skip=page*30});
    }

    public async Task<JsonObject> Manage(Staff actor,PdaChange change)
    {
        await using var conn=await source.OpenConnectionAsync();
        await using var tx=await conn.BeginTransactionAsync();
        var db=new Db(conn);
        var schema=await Resolve(db,actor,change.Site);
        var code=(change.Code??"").Trim().ToUpperInvariant();
        var name=(change.Name??"").Trim();
        var reason=(change.Reason??"").Trim();
        PdaPolicy.Manage(change.Action,code,name,change.Minimum,change.Revision,reason);
        var issue=change.Action is "issue" or "renew";
        var secret=issue?Convert.ToHexString(RandomNumberGenerator.GetBytes(10)):"";
        var args=new {code,name,change.Minimum,change.Revision,reason,change.Action,actor=actor.Login,home,hash=Terminals.Hash(secret)};
        var sql=change.Action switch {
            "issue" => $"""
                insert into {schema}.pda_devices(code,name,minimum,enrollment,expires)
                values(@code,@name,@minimum,@hash,now()+interval '10 minutes') on conflict do nothing
                """,
            "renew" => $"""
                update {schema}.pda_devices set enrollment=@hash,expires=now()+interval '10 minutes',
                  disabled=false,terminal=null,last_seen=null,version=null,model=null,last_login=null,revision=revision+1
                where code=@code and revision=@revision and proof is null
                """,
            "minimum" => $"""
                update {schema}.pda_devices set minimum=@minimum,revision=revision+1 where code=@code and revision=@revision
                """,
            _ => $"""
                update {schema}.pda_devices set disabled=true,proof=null,enrollment=null,expires=null,revision=revision+1
                where code=@code and revision=@revision and not disabled
                """
        };
        if(await db.Exec(sql,args)!=1)throw new Rule("编号已存在或设备状态已变化，请刷新后复核",409);
        if(change.Action=="disable")
        {
            await db.Exec($"""
                update {schema}.grants set blocked=true where active and terminal=
                  (select terminal::text from {schema}.pda_devices where code=@code);
                update {schema}.terminals set active=false,terminal=null,proof=null,revision=revision+1,updated=now()
                where terminal=(select terminal::text from {schema}.pda_devices where code=@code)
                """,args);
        }
        await db.Exec($"""
            insert into {schema}.pda_history(code,revision,actor,home,action,reason,minimum)
            select code,revision,@actor,@home,@action,@reason,minimum from {schema}.pda_devices where code=@code
            """,args);
        await tx.CommitAsync();
        var result=new JsonObject{["revision"]=change.Revision+1};
        if(issue)result["activation"]=secret;
        return result;
    }

    public async Task<string> Activate(PdaActivation body,Guid terminal,int version)
    {
        var code=(body.Code??"").Trim().ToUpperInvariant();
        var model=(body.Model??"").Trim();
        if(code.Length!=20 || model.Length is <1 or >80 || terminal==Guid.Empty || version<1)
            throw new Rule("请在 PDA 应用输入有效激活码",403);
        var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        await using var conn=await source.OpenConnectionAsync();
        var db=new Db(conn);
        if(await db.Exec("""
            with activated as (
              update pda_devices set proof=@proof,enrollment=null,expires=null,terminal=@terminal,
                version=@version,model=@model,last_seen=now(),revision=revision+1
              where enrollment=@hash and expires>now() and not disabled and minimum<=@version
                and not exists(select 1 from grants where active and terminal=@terminal::text)
              returning code,revision,minimum)
            insert into pda_history(code,revision,actor,home,action,reason,minimum)
            select code,revision,'PDA',@home,'activate',@model,minimum from activated
            """,new{proof=Terminals.Hash(token),hash=Terminals.Hash(code),home,terminal,version,model})!=1)
            throw new Rule("激活码无效、已过期、版本过低或仍有离线预留",403);
        return token;
    }

    public async Task<string> Check(string token,int version,string? login,string browser)
    {
        if(token.Length!=64 || version<1) throw new Rule("请先激活本机或核对停用状态",403);
        await using var conn=await source.OpenConnectionAsync();
        var db=new Db(conn);
        var args=new{hash=Terminals.Hash(token),version,login=login??"",browser};
        var device=await db.One("""
            select code,minimum from pda_devices where proof=@hash and not disabled
            and (@browser='' or terminal::text=@browser)
            """,args) ?? throw new Rule("设备已停用或凭据失效，请联系管理员",403);
        if(!PdaPolicy.AcceptVersion(version,device.Int("minimum")))
            throw new Rule("设备版本过低，请安装管理员核准的新版应用",403);
        await db.Exec("""
            update pda_devices set last_seen=now(),version=@version,last_login=coalesce(nullif(@login,''),last_login)
            where proof=@hash and (last_seen<now()-interval '30 seconds' or version<>@version
              or (@login<>'' and last_login is distinct from @login))
            """,args);
        return device.Str("code");
    }
}
