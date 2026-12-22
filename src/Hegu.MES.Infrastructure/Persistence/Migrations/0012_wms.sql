-- Location quantities partition existing stock. No opening movements or synthetic receipts.
create table storage_bins(
 code text primary key, warehouse text not null, zone text not null check(zone in ('原料库','包材库','冷库','成品库')),
 area text not null,rack text not null,slots int not null check(slots between 1 and 10000),
 route int not null check(route between 1 and 999999),cycle int not null check(cycle between 1 and 365),
 enabled boolean not null,revision int not null,editor text not null
);
create index bin_route on storage_bins(zone,route,code) where enabled;
create table storage_pallets(
 code text primary key,lot text references lots(code),batch text references batches(code),
 bin text not null references storage_bins(code),qty numeric(18,3) not null check(qty>=0),
 revision int not null default 1,placed timestamptz not null default now(),checked date,
 check(num_nonnulls(lot,batch)=1),check(batch is null or qty=trunc(qty))
);
create index pallet_lot on storage_pallets(lot) where qty>0;
create index pallet_batch on storage_pallets(batch) where qty>0;
create index pallet_bin on storage_pallets(bin) where qty>0;
create table storage_moves(
 operation text primary key references events(id) deferrable initially deferred,
 pallet text not null references storage_pallets(code),origin text references storage_bins(code),
 destination text references storage_bins(code),before_qty numeric(18,3) not null,after_qty numeric(18,3) not null,
 counted numeric(18,3),created timestamptz not null default now()
);
create index pallet_history on storage_moves(pallet,created desc);
create index storage_history on storage_moves(created desc,operation);
create trigger protect_storage before update or delete on storage_moves for each row execute function preserve_audit();
create trigger keep_storage before truncate on storage_moves for each statement execute function preserve_audit();

create view bin_usage as select b.*,coalesce(p.used,0) used,b.slots-coalesce(p.used,0) free
 from storage_bins b left join (select bin,count(*) used from storage_pallets where qty>0 group by bin) p on p.bin=b.code;

create view storage_stock as
 select '物料' kind,l.code source,l.material sku,m.name,m.unit,l.zone,l.qty total,l.received_at arrived,l.expires,
 case when l.frozen then '冻结或待检' when l.expires<current_date then '过期'
 when upstream_frozen(l.code) then '上游冻结'
 when exists(select 1 from stock_counts c where c.lot=l.code and status='待确认') then '盘点待复核' end blocked,
 l.qty-coalesce((select sum(qty) from storage_pallets where lot=l.code and qty>0),0) staging
 from lots l join materials m on l.material=m.code where l.qty>0
 union all
 select '成品',b.code,b.product,p.name,'箱','成品库',b.qty-b.shipped,b.released,null,
 case when exists(select 1 from recalls r where r.batch=b.code and r.status<>'已排除') then '隔离或召回' end,
 b.qty-b.shipped-coalesce((select sum(qty) from storage_pallets where batch=b.code and qty>0),0)
 from batches b join products p on p.code=b.product where b.state='已放行' and b.qty>b.shipped and b.rules->>'wipMaterial' is null;
