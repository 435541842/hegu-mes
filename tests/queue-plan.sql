-- Safe to run on either side of 0051. The temporary copy has no customer rows or triggers.
\set ON_ERROR_STOP on
begin;
create temporary table transfers (like public.transfers including indexes including defaults);
insert into transfers(id,actor,role_key,actor_version,full_name,kind,format,stage,status,expired)
select gen_random_uuid(),'admin','admin','demo','test','库存明细','xlsx','导出','已完成',true
from generate_series(1,100000);
analyze transfers;
explain (analyze,buffers,format json)
select id from transfers where (status='排队中' or (status='处理中' and slot=1))
 and not exists(select 1 from transfer_guard where until_at>now())
 order by (slot is not null) desc,created,id for update skip locked limit 1;
rollback;
