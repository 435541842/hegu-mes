namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
using Npgsql;

static class GroupQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string? month,DateOnly? day,
        int page,string kind,string q,CancellationToken ct)
    {
        if(page is <0 or >1000000 || q.Length>80 || kind is not ("" or "标准" or "计划" or "调拨"))
            throw new Rule("请核对单据筛选条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        var access=staff.Role=="custom"?await ScopedAccess.Load(db,staff):null;
        bool Menu(string key)=>access?.Roles.Any(r=>r.Menus.Contains(key))==true;
        var admin=staff.Role=="admin";
        if(staff.Role is not ("admin" or "leader" or "viewer" or "warehouse") && !Menu("group"))throw AccessProfile.Denied();
        var finance=staff.Role is "admin" or "viewer" || (Menu("profit") && Menu("costing"));
        var energy=staff.Role is "admin" or "viewer" or "leader" || Menu("energy");
        var catalog=staff.Role is "admin" or "leader" || Menu("base") || Menu("planning") ||
            access?.Roles.Any(r=>r.Actions.Contains("groupCatalog")||r.Actions.Contains("groupImport")||r.Actions.Contains("groupAccept")||r.Actions.Contains("groupPlan"))==true;
        var identity=await db.Get("select quote_ident(hub) hub,site,hub=current_schema() head from group_identity");
        var site=identity.Str("site");
        var head=identity.Flag("head");
        var hub=identity.Str("hub");
        var today=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8));
        var period=CostPeriod.Month(month??today.ToString("yyyy-MM"),today,false);
        day??=today;
        if(day<today.AddYears(-3)||day>today.AddYears(3))throw new Rule("排产日期超出范围");
        var args=new{site,head,admin,actor=staff.Login,kind,skip=page*30,catalog,q=q.Trim()};
        var board=await db.Get($"""
            with permitted as (
              select n.code,n.name,n.parent,quote_ident(n.space) space from {hub}.group_nodes n
              where n.space is not null and (n.code=@site or @head and (@admin or exists(
                select 1 from {hub}.group_rights r where r.site=n.code and r.login=@actor and enabled)))
            ), docs as (
              select ticket,kind,origin,destination,status,revision,actor,created,note,handled,handler,reply,shipment,result,
              case when @catalog then payload else payload-'recipe' end payload
              from {hub}.group_board where (@kind='' or kind=@kind) and (kind='调拨' or @catalog)
                and ((not @head and (destination=@site or (kind='调拨' and origin=@site))) or
                  (@head and origin in(select code from permitted) and destination in(select code from permitted)))
                and (@q='' or strpos(lower(concat_ws(' ',ticket,origin,destination,status,payload->>'code',
                    payload->>'product',payload->'material'->>'code',shipment->>'lot',result->>'lot',result->>'wo')),lower(@q))>0)
              order by created desc,ticket limit 31 offset @skip
            )
            select (select json_agg(p order by code) from permitted p) sites,
             coalesce((select json_agg(d order by created desc,ticket) from docs d),'[]') docs,
             coalesce((select json_agg(json_build_object('code',code,'name',name,'parent',parent) order by code)
                 from {hub}.group_nodes where space is null and @head and @admin),'[]') units,
             coalesce((select json_agg(r order by login,site) from {hub}.group_rights r where @admin and @head),'[]') grants
            """,args);
        var sites=board["sites"]!.AsArray();
        foreach(var node in sites)
        {
            var row=node!.AsObject();
            var schema=row.Str("space");
            row.Remove("space");
            if(!head || !admin)row.Remove("parent");
            row["stats"]=await Summary(db,schema,day.Value,period,finance,energy);
        }
        var docs=board["docs"]!.AsArray();
        board["more"]=docs.Count>30;
        if(docs.Count>30)docs.RemoveAt(30);
        board["head"]=head;board["site"]=site;board["admin"]=admin;
        board["finance"]=finance;board["energy"]=energy;
        board["today"]=today.ToString("yyyy-MM-dd");board["month"]=period.ToString("yyyy-MM");
        board["day"]=day.Value.ToString("yyyy-MM-dd");
        return board;
    }

    static async Task<JsonObject> Summary(Db db,string schema,DateOnly day,DateOnly period,bool finance,bool energy)
    {
        var args=new{day,period};
        var row=await db.Get($"""
            with planned as (select line,sum(plan) boxes from {schema}.orders where day=@day
              and state in ('待开工','生产中','已完工') group by line),
            capacity as (select l.id,l.name,c.boxes capacity,coalesce(p.boxes,0) planned,
                c.boxes-coalesce(p.boxes,0) remaining from {schema}.lines l
                left join {schema}.line_capacity c on c.line=l.id and c.day=@day left join planned p on p.line=l.id)
            select (select json_agg(c order by id) from capacity c) lines,
              (select count(*) from {schema}.orders where state='生产中') running,
              (select coalesce(sum(r.qty),0) from {schema}.reports r join {schema}.batches b on r.batch=b.code
                where confirmed and not voided and b.rules->>'wipMaterial' is null and cost_month(r.occurred_at)=@period) output,
              (select count(*) from {schema}.lots where qty>0 and (frozen or expires<current_date)) blocked
            """,args);
        if(finance)row["finance"]=await db.Get($"""
            with run as (select code from {schema}.cost_runs order by created desc,code limit 1),
            sales as (select case when d.exchange is null then (d.qty-d.returned)*s.price else 0 end revenue,
                 r.actual*d.qty/nullif(r.qty,0) cost
              from {schema}.sales_delivery d join {schema}.sale_totals s on s.code=d.sale
              left join {schema}.cost_results r on r.batch=d.batch and r.run=(select code from run)
              where cost_month(d.at)=@period)
            select round(coalesce(sum(revenue),0),2) revenue,
              count(*) filter(where cost is null) missing,
              case when count(*)=count(cost) then round(coalesce(sum(revenue-cost),0),2) end profit,
              (select count(*) from {schema}.shipments s where cost_month(s.at)=@period and
                 not exists(select 1 from {schema}.sale_dispatch d where d.shipment=s.id)) unlinked,
              (select amount from {schema}.cost_periods where period=@period and kind='结转') settled
              from sales
            """,args);
        if(energy)row["energy"]=await db.One($"""
            select energy->'fees' fees,(select jsonb_object_agg(kind,volume) from (
              select e->>'kind' kind,sum((e->>'usage')::numeric) volume
              from jsonb_array_elements(energy->'details') e group by e->>'kind') totals) usage
            from {schema}.current_pools where period=@period and energy is not null
            """,args);
        return row;
    }
}
