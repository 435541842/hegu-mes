namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class TelemetryQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string machine,string q,
        int page,DateTimeOffset? before,CancellationToken ct)
    {
        if(machine.Length>48 || q.Length>80 || page is <0 or >100000)throw new Rule("查询参数无效");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        int[] lines=[];
        if(staff.Role=="custom")
        {
            var access=await ScopedAccess.Load(db,staff);
            if(!access.Roles.Any(r=>r.Menus.Contains("telemetry")))throw AccessProfile.Denied();
            lines=access.Lines;
        }
        else if(staff.Role is not ("admin" or "leader" or "operator" or "viewer"))throw AccessProfile.Denied();
        var args=new{machine,lines,full=staff.Role!="custom",q=q.Trim().ToLowerInvariant(),skip=page*30,
            until=before?.ToUniversalTime()??DateTimeOffset.UtcNow.AddMinutes(1)};
        var result=await db.Get("""
          with visible as (
            select m.code machine,m.name,m.line,m.unit,m.protocol,m.point,m.enabled asset_enabled,
              coalesce(b.enabled,false) enabled,coalesce(b.revision,0) revision,
              coalesce(b.timeout_seconds,60) timeout_seconds,b.low,b.high
            from machines m left join io_current b on b.machine=m.code
            where (@full or m.line=any(@lines)) and (@machine='' or m.code=@machine)
              and strpos(lower(concat_ws(' ',m.code,m.name,m.point,m.line)),@q)>0
            order by m.line,m.code limit 31 offset @skip
          )
          select now() as at,coalesce(json_agg(x order by x.line,x.machine),'[]') as rows from (
            select v.*,s.observed,s.received,s.total,s.rejects,s.running,s.grams,s.fault,
             case when not v.asset_enabled then '设备停用' when not v.enabled then '未启用'
              when s.observed is null then '待采集'
              when s.observed<now()-make_interval(secs=>v.timeout_seconds) then '离线'
              when s.fault is not null then s.fault
              when s.grams<v.low or s.grams>v.high then '重量越限'
              when s.running=false then '设备停止' else '在线' end status
             from visible v left join lateral (
               select * from io_samples where machine=v.machine and revision=v.revision order by observed desc limit 1
             ) s on true
          ) x
          """,args);
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>30;
        if(rows.Count>30)rows.RemoveAt(30);
        if(machine=="")return result;
        if(rows.Count!=1)throw AccessProfile.Denied();
        var history=await db.Get("""
          select coalesce(json_agg(t order by t.observed desc),'[]') samples from (
            select s.id,s.observed,s.received,s.revision,s.total,s.rejects,s.running,s.grams,s.fault,
              b.low,b.high,(s.grams<b.low or s.grams>b.high) outside
            from io_samples s join io_bindings b using(machine,revision)
            where s.machine=@machine and s.observed<@until order by s.observed desc limit 101
          ) t
          """,args);
        var samples=history["samples"]!.AsArray();
        result["older"]=samples.Count>100;
        if(samples.Count>100)samples.RemoveAt(100);
        result["samples"]=samples.DeepClone();
        result["changes"]=JsonNode.Parse(await db.Scalar("""
            select coalesce(json_agg(x),'[]') from (
              select b.revision,b.enabled,b.point,b.protocol,b.low,b.high,b.timeout_seconds,b.note,e.actor,e.at
              from io_bindings b join events e on b.operation=e.id where b.machine=@machine order by b.revision desc limit 20
            ) x
            """,args));
        return result;
    }
}
