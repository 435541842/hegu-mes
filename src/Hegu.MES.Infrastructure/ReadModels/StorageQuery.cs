namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class StorageQuery
{
    const string Active="""
        select p.*,j.task pending,b.warehouse,b.area,b.rack,b.route,b.cycle,s.*,coalesce(p.checked,p.placed::date)+b.cycle due,
          (select method from stock_policy where id=1) method
        from storage_pallets p join storage_bins b on b.code=p.bin
        join storage_stock s on s.source=coalesce(p.lot,p.batch) and (s.kind='物料')=(p.lot is not null)
        left join wh_status j on j.pallet=p.code and j.active
        where p.qty>0
        """;

    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string section,string query,int page,CancellationToken ct)
    {
        if(query.Length>120 || page is <0 or >1000000)throw new Rule("请检查查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(staff.Role=="custom")
        {
            if(!(await ScopedAccess.Load(db,staff)).Roles.Any(r=>r.Menus.Contains("wms")))throw AccessProfile.Denied();
        }
        else if(staff.Role is not ("admin" or "leader" or "warehouse" or "viewer"))throw AccessProfile.Denied();
        var sql=section switch
        {
            "tasks"=>"""
                select j.task,j.kind channel,j.pallet code,j.origin bin,j.destination,j.qty,j.warehouse,j.revision,j.status,
                  j.active,j.created,j.claimed,j.reported,j.observed,j.detail,j.closed,e.actor,e.note,ce.actor closer,ce.note conclusion,
                  a.kind,a.source,a.unit,a.name,a.blocked,a.zone
                from wh_status j join events e on e.id=j.task left join events ce on ce.id=j.closed_by
                join storage_pallets p on p.code=j.pallet
                left join storage_stock a on a.source=coalesce(p.lot,p.batch) and (a.kind='物料')=(p.lot is not null)
                where strpos(lower(concat_ws(' ',j.task,j.warehouse,j.kind,j.pallet,j.origin,j.destination,j.status,p.lot,p.batch)),@q)>0
                order by j.active desc,j.created desc,j.task
                """,
            "supply"=>"""
                with supply as materialized (select * from wh_supply),
                needs as (
                  select code,warehouse,zone,material,
                    row_number() over(partition by warehouse,zone,material order by route,code) priority
                  from supply where low and available>0 and held=0
                ), candidates as (
                  select s.warehouse,s.zone,a.sku material,p.code,p.lot,p.qty,p.revision,p.bin,a.name,a.kind,a.unit,a.expires,
                    row_number() over(partition by s.warehouse,s.zone,a.sku order by
                      case when (select method from stock_policy where id=1)='FEFO' then a.expires end,
                      a.arrived,a.expires,s.route,p.bin,p.code) priority
                  from storage_pallets p join storage_stock a on a.kind='物料' and a.source=p.lot
                  join storage_bins s on s.code=p.bin
                  where p.qty>0 and a.blocked is null and s.enabled
                    and exists(select 1 from needs where warehouse=s.warehouse and zone=s.zone and material=a.sku)
                    and not exists(select 1 from wh_current where bin=p.bin and enabled)
                    and not exists(select 1 from wh_status where pallet=p.code and active)
                )
                select b.*,case when c.code is not null then json_build_object('code',c.code,'source',c.lot,
                  'qty',c.qty,'revision',c.revision,'bin',c.bin,'name',c.name,'kind',c.kind,'unit',c.unit,
                  'zone',c.zone,'expires',c.expires,'suggested',b.code) end suggestion
                from supply b left join needs n on n.code=b.code
                left join candidates c on (c.warehouse,c.zone,c.material,c.priority)=(n.warehouse,n.zone,n.material,n.priority)
                where strpos(lower(concat_ws(' ',b.code,b.material,b.name,b.zone,b.warehouse,b.area,b.rack)),@q)>0
                order by b.low desc,b.warehouse,b.route,b.code
                """,
            "map"=>"""
                with page_bins as materialized (
                  select * from wh_bins
                  where strpos(lower(concat_ws(' ',code,warehouse,zone,area,rack,material)),@q)>0
                  order by warehouse,zone,area,rack,route,code limit 41 offset @skip
                ), restrictions as (
                  select p.bin,count(*) filter(where s.blocked is not null) blocked
                  from page_bins b join storage_pallets p on p.bin=b.code and p.qty>0
                  join storage_stock s on s.source=coalesce(p.lot,p.batch) and (p.lot is not null)=(s.kind='物料')
                  group by p.bin
                )
                select b.*,coalesce(t.blocked,0) blocked_count
                from page_bins b left join restrictions t on t.bin=b.code
                order by b.warehouse,b.zone,b.area,b.rack,b.route,b.code
                """,
            "bins"=>"""
                select * from wh_bins where strpos(lower(concat_ws(' ',code,warehouse,zone,area,rack)),@q)>0
                order by enabled desc,warehouse,route,code
                """,
            "staging"=>"""
                select s.*,rec.code suggested,rec.warehouse,rec.area,rec.rack from storage_stock s
                left join lateral (
                  select b.* from wh_bins b where b.zone=s.zone and b.enabled and b.available>0 and s.blocked is null
                    and (b.replenishing is not true or b.material=s.sku)
                  order by exists(select 1 from storage_pallets p where p.bin=b.code and p.qty>0
                    and (p.lot=s.source and s.kind='物料' or p.batch=s.source and s.kind='成品')) desc,
                    b.replenishing desc nulls last,b.route,b.available desc,b.code limit 1
                ) rec on true
                where s.staging>0 and strpos(lower(concat_ws(' ',s.source,s.sku,s.name,s.zone)),@q)>0
                order by s.blocked nulls first,s.expires,s.arrived,s.kind,s.source
                """,
            "pallets" or "cycle" or "picking" or "contents"=> $"""
                select * from ({Active}) a
                where strpos(lower(concat_ws(' ',code,source,sku,name,bin,warehouse,zone,area,rack)),@q)>0
                {Order(section)}
                """,
            "history"=>"""
                select m.*,e.action,e.actor,e.note,p.lot,p.batch,c.status,c.reviewer,c.decision
                from storage_moves m join events e on e.id=m.operation join storage_pallets p on p.code=m.pallet
                left join count_history c on c.id=m.operation
                where strpos(lower(concat_ws(' ',m.pallet,p.lot,p.batch,m.origin,m.destination,e.actor)),@q)>0
                order by m.created desc,m.operation
                """,
            "capacity"=>"""
                select warehouse,zone,count(*) bins,sum(slots) slots,sum(used) used,sum(available) free,sum(held) held,
                  round(sum(used)*100.0/sum(slots),1) rate
                from wh_bins where enabled and strpos(lower(concat_ws(' ',warehouse,zone)),@q)>0
                group by warehouse,zone order by rate desc,warehouse,zone
                """,
            "turnover"=>"""
                with changes as (
                  select lot,sum(warehouse*(at::date-(current_date-29))) weighted,
                    sum(case when action='issue' then qty when action in ('return','remainder') then -qty else 0 end) issued
                  from lot_movements where at>=(current_date-29) group by lot
                ), totals as (
                  select m.code,m.name,m.unit,sum(l.qty) qty,sum(coalesce(c.issued,0)) issued,
                    sum(l.qty*30-coalesce(c.weighted,0))/30 average
                  from lots l join materials m on m.code=l.material left join changes c on c.lot=l.code
                  where strpos(lower(concat_ws(' ',m.code,m.name)),@q)>0 group by m.code,m.name,m.unit
                )
                select code,name,unit,qty,issued,round(average,3) average,
                  case when average>0 then round(issued/average,2) end turns
                from totals order by issued/ nullif(average,0) desc nulls last,code
                """,
            _=>throw new Rule("未知仓储查询")
        };
        // Page before stock lookups to bound the number of bin and batch evaluations.
        if(section!="map")sql+=" limit 41 offset @skip";
        var result=await db.Get($"""
            select current_date today,(select method from stock_policy where id=1) method,
              (select coalesce(sum(slots),0) from storage_bins where enabled) slots,
              (select count(*) from storage_pallets where qty>0) used,
              (select count(*) from wh_status where active and destination is not null) held,
              (select count(*) from wh_status where active) jobs,
              (select count(*) from wh_supply where low) low,
              (select count(*) from storage_pallets p join storage_bins b on b.code=p.bin
                where p.qty>0 and p.lot is not null and coalesce(p.checked,p.placed::date)+b.cycle<=current_date) due,
              coalesce((select json_agg(x) from ({sql}) x),'[]') rows
            """,new {exact=query.Trim(),q=query.Trim().ToLowerInvariant(),skip=page*40});
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>40;
        if(rows.Count>40)rows.RemoveAt(40);
        return result;
    }

    static string Order(string section)=>section switch
    {
        "contents"=>"and bin=@exact order by code",
        "cycle"=>"and lot is not null order by due,warehouse,route,bin,code",
        "picking"=>"""
            and blocked is null and pending is null order by kind,sku,case when method='FEFO' then expires end,
            arrived nulls first,expires,warehouse,route,bin,code
            """,
        _=>"order by warehouse,route,bin,code"
    };
}
