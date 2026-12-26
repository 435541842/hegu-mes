namespace Hegu.MES.Infrastructure;

// Only SQL fragments owned by the server are interpolated. The page boundary
// is resolved inside the same repeatable-read transaction as its dependents.
internal sealed record BatchWindow(string Before, string Search, string Status, bool Dashboard)
{
    public const string Dependencies = "batches reports allocations grants recalls inspections";
    public string Prefix(bool scoped)
    {
        var access = scoped ? "and exists(select 1 from orders z where z.code=b.wo and z.line=any(@lines))" : "";
        var seek = Before == "" ? "" : "and (coalesce(b.started,'-infinity'),b.code)<(select stamp,code from anchor)";
        return $"""
          with anchor as (
            select coalesce(b.started,'-infinity') stamp,b.code from batches b where b.code=@before {access}
          ), history as materialized (
            select b.code,coalesce(b.started,'-infinity') stamp from batches b
            where b.state<>'生产中' {access} {seek}
              and (@status='' or b.state=@status)
              and (@search='' or strpos(lower(b.code),lower(@search))>0 or strpos(lower(b.wo),lower(@search))>0)
            order by coalesce(b.started,'-infinity') desc,b.code desc limit 26
          ), pinned as (
            select code from batches where state='生产中'
            union select a.batch from grants g join allocations a on a.id=g.allocation where g.active
            union select batch from reports where not confirmed and not voided
            union select batch from recalls where status in ('隔离中','召回中')
            union select i.batch from inspections i where not i.passed
              and not exists(select 1 from inspections r where r.previous_id=i.id)
          ), selected_codes as (
            select code from pinned
            union (select code from history order by stamp desc,code desc limit 25)
          ), working as materialized (
            select b.* from selected_codes k join batches b using(code) where true {access}
          ), page_info as (
            select json_build_object(
              'next',case when (select count(*) from history)>25 then
                (select code from history order by stamp desc,code desc offset 24 limit 1) end,
              'invalid',@before<>'' and not exists(select 1 from anchor),
              'count',least(25,(select count(*) from history)),
              'pending',(select count(*) from batches b where state='待放行' {access})
            ) as info
          ),
          """;
    }

    public static string Orders(bool scoped)
    {
        var access = scoped ? "and line=any(@lines)" : "";
        return $"""
          assigned as materialized (
            select o.*,coalesce(s.done,0) done,s.latest from (
              select * from orders where state='生产中' {access}
              union select * from orders where code in (select wo from working) {access}
              union (select * from orders where true {access} order by day desc,code desc limit {(scoped ? 1000 : 250)})
            ) o cross join lateral (
              select sum(qty) done,(select code from batches where wo=o.code order by started desc,code desc limit 1) latest
              from batches where wo=o.code
            ) s
          )
          """;
    }

    // Match batch_usage and production_totals, restricting movements and weights
    // before grouping. The global views remain available to reports and exports.
    public const string Metrics = """
      , moves as (
        select e.batch,l.material,
          sum(case when action='remainder' then 0 else e.qty end) gross,
          sum(case when action='remainder' then e.qty else 0 end) returned
        from working b join events e on e.batch=b.code join lots l on l.code=e.lot
        where e.action in ('feed','sync','correct','reconcile','remainder','undoFeed') and e.batch is not null
        group by e.batch,l.material
      ), amounts as (
        select b.code batch,m.code material,m.name,m.unit,m.kind,(b.unit_weights->>m.code)::numeric(14,6) kg,
          coalesce(a.gross,0) gross,coalesce(a.returned,0) returned,coalesce(a.gross-a.returned,0) net,
          (b.rules->'rates'->>m.code)::numeric*b.qty standard
        from working b cross join lateral unnest(b.bom) x(code) join materials m on m.code=x.code
        left join moves a on a.batch=b.code and a.material=m.code
      ), window_usage as materialized (
        select *,net-standard variance,
          case when kind='包材' and net>0 and standard>0
            then round(greatest(net-standard,0)*100/net,2) end packaging_loss_pct
        from amounts
      ), inputs as (
        select batch,case when bool_and(kg is not null and net>0) then sum(kg*net) end input_kg,
          string_agg(material,', ' order by material) filter(where kg is null or net<=0) missing
        from window_usage where kind<>'包材' group by batch
      ), weights as (
        select batch,case when bool_and(scrap_kg is not null) then sum(scrap_kg) end scrap_kg,
          case when bool_and(loose_kg is not null) then sum(loose_kg) end loose_kg
        from reports where confirmed and not voided and batch in (select code from working) group by batch
      ), totals as (
        select b.code batch,b.qty,b.state,b.product,b.wo,o.line,b.started,b.closed,
          (b.rules->>'caseKg')::numeric*b.qty output_kg,i.input_kg,i.missing,w.scrap_kg,w.loose_kg
        from working b join orders o on o.code=b.wo
        left join inputs i on i.batch=b.code left join weights w on w.batch=b.code
      ), window_totals as (
        select *,case when input_kg>0 and qty>0 then round(output_kg*100/input_kg,2) end yield_pct from totals
      )
      """;

    public string? Section(string key) => key switch
    {
        "orderSummary" when Dashboard => """
          (select json_agg(g order by line,state,today) from (
            select o.line,o.state,o.day=(select production_date(now())) today,
                   sum(o.plan) plan,count(*) n,coalesce(sum(b.done),0) done
            from orders o left join (select wo,sum(qty) done from batches group by wo) b on b.wo=o.code
            group by o.line,o.state,today
          ) g)
          """,
        "batchPage" => "(select info from page_info)",
        "orders" => "(select json_agg(o order by o.day desc,o.code desc) from assigned o)",
        "batches" => """
          (select json_agg(b order by b.started desc,b.code desc) from (
            select x.*,
              (select jsonb_build_object('code',i.industry,'bulk',i.bulk,'cleared',i.vessel is not null,'first',i.first_ok,
                 'bulkPhase',i.bulk_phase,'finalPhase',i.final_phase) from industry_current i where i.batch=x.code) industry,
              (select w.lot from wip_lots w where w.batch=x.code) wip_lot,
              (select status from recalls where batch=x.code and status<>'已排除') recall,
              (select max(occurred_at) from reports r where r.batch=x.code and not r.voided) last_report
            from working x) b)
          """,
        "allocations" => "(select json_agg(a order by id) from allocations a where batch in (select code from working))",
        "checks" => "(select json_agg(c order by c.at desc,c.id desc) from inspection_history c where batch in (select code from working))",
        "usage" => "(select json_agg(u order by u.material,u.batch) from window_usage u)",
        "totals" => "(select json_agg(t order by t.started desc,t.batch desc) from window_totals t)",
        _ => null
    };
}
