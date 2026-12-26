namespace Hegu.MES.Infrastructure;

static class Queries
{
    // Only server-owned fragments can be selected. Each view lists its mutable sources.
    public static readonly (string Key, string Sources, string Query)[] Sections = [
        ("people","users", """
            case when @admin then (select json_agg(u order by u.login) from
                  (select login,role_key,full_name,revision,enabled,emergency from users) u) end
            """),
        ("terminals","terminals", """
            (select json_agg(t order by t.line,t.device) from (
                  select line,device,revision,updated,active,expires,coalesce(expires>now(),false) as pairing,
                  coalesce(terminal=@terminal and proof=@proof and active,false) as local from terminals
                ) t)
            """),
        ("schedules","shift_schedules", """
            (select json_agg(s order by s.effective desc) from
            (select effective,to_char(morning,'HH24:MI') morning,to_char(evening,'HH24:MI') evening,revision,edited_by from shift_schedules) s)
            """),
        ("faults","device_faults", """
            (select json_agg(f order by f.reported desc) from device_faults f where closed is null)
            """),
        ("scanners","scanner_trials terminals device_faults","""
            (select json_agg(t) from (
              select distinct on (s.line,s.device) s.line,s.device,s.mode,s.started,s.finished,s.passed,s.note,s.actor
              from scanner_trials s join terminals t on t.line=s.line and t.device=s.device
              where t.active and t.revision=s.terminal_revision
                and (@admin or (t.terminal=@terminal and t.proof=@proof))
                and not exists(select 1 from device_faults f where f.line=s.line and f.device=s.device
                  and (f.closed is null or f.closed>=s.started))
              order by s.line,s.device,s.started desc
            ) t)
            """),
        ("trials","printer_trials", """
            case when @admin then (select json_agg(t) from
              (select distinct on (printer) printer,revision,started,finished,passed,note,actor from printer_trials order by printer,started desc) t) end
            """),
        ("printers","printers", """
            (select json_agg(p order by p.name) from printers p)
            """),
        ("materials","materials", """
            (select json_agg(m order by m.code) from materials m)
            """),
        ("products","products", """
            (select json_agg(p order by p.code) from products p)
            """),
        ("lines","lines", """
            (select json_agg(l order by l.id) from lines l)
            """),
        ("policy","stock_policy","(select to_jsonb(p)-'id' from stock_policy p)"),
        ("paged","lots orders partners shipments printjobs stock_counts", """
            json_build_object('lots',exists(select 1 from lots offset 250),
                 'orders',exists(select 1 from orders offset 250),'partners',exists(select 1 from partners offset 250),
                 'shipments',exists(select 1 from shipments offset 250),'jobs',exists(select 1 from printjobs offset 250),
                 'counts',exists(select 1 from stock_counts offset 250))
            """),
        ("orderSummary","orders", """
            (select json_agg(g) from (select line,state,day=(select production_date(now())) as today,sum(plan) as plan,count(*) as n
              from orders group by line,state,today) g)
            """),
        ("lots","lots allocations allocation_balance stock_policy batches", """
            (with chosen as materialized (
                (select code from lots order by expires,code limit 250)
                union select lot from allocations where qty>0 or reserved>0
                union (select code from lots where frozen order by code limit 10)
              ), selected as materialized (select l.* from chosen c join lots l on l.code=c.code),
              preferred as materialized (select material, first_stock(material,method) preferred_code from
                   (select distinct material from selected) m cross join stock_policy)
              select json_agg(l order by l.expires,l.code) from (
                select x.*,p.preferred_code, w.batch wip_batch,upstream_frozen(x.code) upstream,
                  coalesce((select state<>'已放行' from batches where code=w.batch),false) wip_pending,coalesce(a.on_line,0) on_line,coalesce(a.reserved,0) reserved
                  from selected x join preferred p using(material) left join wip_lots w on w.lot=x.code
                  left join (select lot,sum(qty) on_line,sum(reserved) reserved from allocations where qty>0 or reserved>0 group by lot) a on a.lot=x.code
              ) l)
            """),
        ("warnings","lots stock_policy allocations allocation_balance", """
            (select json_build_object('urgent',count(*) filter(where frozen or upstream_frozen(code) or expires<current_date),
             'expired',count(*) filter(where expires<current_date),'soon',count(*) filter(where expires between current_date and current_date+warning),
             'total',count(*)) from lots cross join stock_policy where (frozen or upstream_frozen(code) or expires<=current_date+warning)
             and (qty>0 or exists(select 1 from allocations a where a.lot=lots.code and a.qty>0)))
            """),
        ("partners","partners", """
            (select json_agg(p order by p.name) from (select * from partners order by name,kind limit 250) p)
            """),
        ("counts","stock_counts lots", """
            (select json_agg(c order by c.at desc) from (select * from count_history order by at desc limit 250) c)
            """),
        ("totals","orders batches materials lots events reports", """
            (select json_agg(t order by t.started desc) from production_totals t)
            """),
        ("usage","batches materials lots events", """
            (select json_agg(u order by u.material) from batch_usage u)
            """),
        ("orders","orders batches", """
            (select json_agg(o order by o.day desc,o.code desc) from (select * from orders where state='生产中' union select o.* from orders o join (select distinct wo from batches) b on b.wo=o.code union (select * from orders order by day desc,code desc limit 250)) o)
            """),
        ("batchPage", BatchWindow.Dependencies, "null"),
        ("batches","batches reports recalls industry_logs lab_events bulk_uses", """
            (select json_agg(b order by b.started desc) from (select x.*,
              (select jsonb_build_object('code',i.industry,'bulk',i.bulk,'cleared',i.vessel is not null,'first',i.first_ok,
                 'bulkPhase',i.bulk_phase,'finalPhase',i.final_phase) from industry_current i where i.batch=x.code) industry,
              (select w.lot from wip_lots w where w.batch=x.code) wip_lot, (select status from recalls where batch=x.code and status<>'已排除') recall, (select max(occurred_at) from reports r where r.batch=x.code and not r.voided) as last_report from batches x) b)
            """),
        ("allocations","allocations allocation_balance", """
            (select json_agg(a) from allocations a)
            """),
        ("grants","grants grant_cutoffs", """
            (select json_agg(g) from (select id,allocation,expires,qty,blocked,owner_login,issued,terminal=@terminal as local,exists(select 1 from grant_cutoffs c where c.grant_id=g.id) cutoff from grants g where active) g)
            """),
        ("reports","reports", """
            (select json_agg(r) from reports r where not confirmed and not voided)
            """),
        ("checks","inspections remedies", """
            (select json_agg(c) from (select * from inspection_history order by at desc) c)
            """),
        ("jobs","printjobs", """
            (select json_agg(j order by j.at desc) from ((select * from printjobs order by at desc,id desc limit 250)
                  union select * from printjobs where state in ('待恢复','待核实','发送中')) j)
            """),
        ("shipments","shipments batches products orders", """
            (select json_agg(s order by s.at desc) from (select * from dispatch_notes order by at desc limit 250) s)
            """),
        ("supervisor","settings", """
            (select supervisor_enabled from settings where id=1)
            """),
        ("minutes","settings", """
            (select offline_minutes from settings where id=1)
            """),
        ("events","events", """
            (select json_agg(e) from (select id,at,action,actor,case when @admin then full_name else left(full_name,1)||'**' end full_name,device,source_device,wo,batch,lot,qty,case when not @admin and action in ('newUser','editUser','accessChange') then '权限变更' else audit_mask(note) end note from events order by at desc,id desc limit @recent) e)
            """),
    ];
    public const string Trace = """
    with seed(code) as (
      select code from batches where code=@code or wo=@code
      union select batch from shipments where slip=@code
      union select batch from wip_lots where lot=@code
    ), origins(lot) as (
      select code from lots where code=@code
      union select lot from wip_lots where batch in (select code from seed)
    ), downstream(lot) as (
      select lot from origins
      union select lot from wip_ancestors where ancestor in (select lot from origins)
    ), direct_batches(code) as (
      select code from seed
      union select batch from industry_batches where bulk=@code
      union select source from bulk_moves where vessel=upper(@code) or destination=upper(@code)
      union select batch from active_inputs where lot in (select lot from downstream) and batch is not null
    ), consumers(code) as (
      select code from direct_batches
      union select batch from bulk_uses where source in (select code from direct_batches)
      union select source from bulk_uses where batch in (select code from direct_batches)
    ), inputs(lot) as (
      select lot from downstream
      union select i.lot from consumers c cross join lateral input_tree(c.code) i
    ), affected(code) as (
      select code from consumers
      union select batch from wip_lots where lot in (select lot from inputs)
    )
    select json_build_object(
     'lots',(select json_agg(l) from lots l where code in (select lot from inputs)),
     'processes',(select json_agg(step order by step.started,step.batch) from (
        select b.code as batch,b.started,b.product,p.name,b.qty,b.state,w.lot,m.unit,l.received,l.zone,l.expires,
          l.frozen or upstream_frozen(l.code) as frozen,
          (select array_agg(distinct i.lot order by i.lot) from active_inputs i where i.batch=b.code) as inputs
        from affected a join batches b on b.code=a.code join products p on p.code=b.product
        left join wip_lots w on w.batch=b.code left join lots l on l.code=w.lot left join materials m on m.code=l.material
        where b.rules ? 'wipMaterial' or exists(select 1 from active_inputs i join wip_lots s on s.lot=i.lot where i.batch=b.code)
     ) step),
     'supplierLinks',(select json_agg(link order by link.at desc,link.id desc) from (
       select e.id,e.at,r.lot,r.slip,r.mode,e.qty,r.zone,null::text as replacement,null::text as delivery
       from supplier_returns r join events e on e.id=r.id where r.lot=@code
       union all
       select e.id,e.at,r.lot,r.slip,r.mode,e.qty,r.zone,p.lot,p.slip
       from replacements p join supplier_returns r on r.id=p.return_id join events e on e.id=p.id
       where r.lot=@code or p.lot=@code
     ) link),
     'batches',(select json_agg(b) from (select x.*,o.line from batches x join orders o on x.wo=o.code where x.code in (select code from affected)) b),
     'checks',(select json_agg(i order by i.at desc) from inspection_history i where batch in (select code from affected)),
     'events',(select json_agg(e) from (select id,original_id,action,lot,batch,qty,audit_mask(note) note,actor,left(full_name,1)||'**' full_name,at,device,source_device from events
       where batch in (select code from affected) or lot=@code order by at desc) e),
     'totals',(select json_agg(t) from production_totals t where batch in (select code from affected)),
     'usage',(select json_agg(u order by u.batch,u.material) from batch_usage u where batch in (select code from affected)),
     'reports',(select json_agg(r) from reports r where batch in (select code from affected)),
     'recalls',(select json_agg(r order by opened_at desc) from recall_summary r where batch in (select code from affected)),
     'shipments',(select json_agg(s) from dispatch_notes s where batch in (select code from affected))
    )::text
    """;
}
static class Seed
{
    public static async Task Load(Db db)
    {
        if (await db.Exists("select 1 from materials limit 1")) return;
        await db.Exec("""
        insert into materials(code,name,unit,kind,days) values
          ('RM01','马铃薯全粉','袋','主料',365),('RM02','精炼植物油','桶','主料',270),
          ('RM03','玉米糁','袋','主料',180),('RM04','花生仁','袋','主料',180),
          ('SP01','烧烤调味粉','袋','辅料',365),('SP02','海盐调味粉','袋','辅料',365),
          ('SP03','香辣调味粉','袋','辅料',365),('SP04','芝士调味粉','袋','辅料',180),
          ('PK01','烧烤薯片膜 80g','卷','包材',730),('PK02','海盐薯片膜 80g','卷','包材',730),
          ('PK03','香辣花生袋 120g','卷','包材',730),('PK04','芝士玉米棒膜 60g','卷','包材',730);
        insert into products(code,name,bom) values
          ('P001','烧烤味薯片 80g','{RM01,RM02,SP01,PK01}'),
          ('P002','海盐味薯片 80g','{RM01,RM02,SP02,PK02}'),
          ('P003','香辣花生 120g','{RM04,RM02,SP03,PK03}'),
          ('P004','芝士玉米棒 60g','{RM03,RM02,SP04,PK04}');
        insert into lots
          select 'L-'||code,code,case kind when '包材' then '新源包装' when '辅料' then '禾味食品' else '丰谷原料' end,
            current_date-12,current_date-12+days,false,240,240,case when kind='包材' then '包材库' else '原料库' end from materials;
        insert into lots
          select 'Y-'||code,code,'丰谷原料',current_date-days+e,current_date+e,false,30,30,'原料库'
          from (values ('SP04',8),('RM01',19),('RM03',24),('SP02',-3)) as x(code,e) join materials using(code);
        insert into partners select distinct '供应商',supplier from lots on conflict do nothing;
        insert into events(id,action,actor,device,lot,qty,at) select 'rc-'||code,'receive','warehouse','W01',code,qty,now()-interval '7 days' from lots;
        update lots set received_at=now()-interval '7 days';
        insert into orders(code,line,product,plan,state)
          select 'MO-'||to_char(current_date,'YYMMDD')||'-'||lpad(n::text,2,'0'),n,
           'P00'||(1+(n-1)%4),p,case when n<9 then '生产中' else '待开工' end
          from unnest(array[2000,1600,1800,1400,2400,1500,1600,1200,1800,1200]) with ordinality x(p,n);
        insert into batches(code,wo,version,bom,rules,config,qty,started)
          select 'B-'||line, o.code,1, bom,rules,(select config from lines where id=o.line),(array[1520,1104,1440,826,1656,1200,992,888])[line],
                 now()-interval '4 hours'
          from orders o join products p on p.code=o.product where o.state='生产中';
        insert into events(id,action,actor,device,wo,batch,qty,at)
          select 'start-'||b.code,'start','leader','D01',wo,b.code,0,started from batches b;
        insert into allocations(id,batch,lot,device,qty)
          select b.code||'-'||m, b.code, 'L-'||m,'D01',18 from batches b, unnest(bom) m;
        update lots l set qty=qty-20*(select count(*) from allocations where lot=l.code);
        insert into events(id,action,actor,device,wo,batch,lot,qty,at)
          select a.id||'-issue','issue','warehouse','D01',wo,b.code,lot,20,started+interval '1 minute' from allocations a join batches b on b.code=a.batch;
        insert into events(id,action,actor,device,wo,batch,lot,qty,at)
          select a.id||'-feed','feed','operator','D01',wo,b.code,lot,2,started+interval '2 minutes' from allocations a join batches b on b.code=a.batch;
        insert into events(id,action,actor,device,wo,batch,qty,at)
          select 'report-'||b.code,'report','operator','D01',wo,b.code,b.qty,now()-line*interval '5 minutes'
          from batches b join orders o on o.code=b.wo;
        insert into reports(id,batch,qty,confirmed,device,occurred_at) select id,batch,qty,true,device,at from events where action='report';
        """);
    }
}
