-- The source is the batch that produced the bulk. Managed stock is opt-in before filling.
create table bulk_lots(
 source text primary key references industry_batches(batch),
 kg numeric(24,9) not null check(kg>0), case_kg numeric(24,9) not null check(case_kg>0),
 made timestamptz not null, expires timestamptz not null check(expires>made)
);
create table bulk_uses(
 batch text primary key references industry_batches(batch),
 source text not null references bulk_lots, unique(source,batch),
 created timestamptz not null default clock_timestamp()
);
create table bulk_moves(
 operation uuid primary key, source text not null references bulk_lots, revision integer not null check(revision>0),
 action text not null check(action in ('入库','分装','领用','退回','申请报损','批准报损','驳回报损','料体完工','到期复检','批准延期')),
 vessel text not null, destination text, batch text, kg numeric(24,9) not null check(kg>0),
 sample uuid unique references lab_samples, until_at timestamptz, request uuid unique references bulk_moves, actor text not null, note text not null, signature text not null,
 created timestamptz not null default clock_timestamp(), unique(source,revision),
 foreign key(source,batch) references bulk_uses(source,batch),
 check((action in ('领用','退回'))=(batch is not null)),
 check((action='到期复检')=(sample is not null)), check((action='批准延期')=(until_at is not null)),
 check((action in ('批准报损','驳回报损','批准延期'))=(request is not null)),
 check((action='分装')=(destination is not null))
);
create index bulk_batch_idx on bulk_moves(batch,revision) where batch is not null;
create index bulk_vessel_idx on bulk_moves(vessel,source);
create index bulk_destination_idx on bulk_moves(destination,source) where destination is not null;
do $$
declare t text;
begin
 foreach t in array array['bulk_lots','bulk_uses','bulk_moves'] loop
   execute format('create trigger bulk_protect before update or delete on %I for each row execute function preserve_audit()',t);
   execute format('create trigger bulk_keep before truncate on %I for each statement execute function preserve_audit()',t);
 end loop;
end $$;
create constraint trigger bulk_refresh after insert on bulk_uses deferrable initially deferred
 for each row execute function touch_version();

-- Pending losses reserve stock until a different reviewer accepts or rejects.
create view bulk_bins as
 select source,vessel,sum(delta) kg,sum(held) held,sum(loss) loss from (
   select m.source,m.vessel,
    case when m.action in ('入库','退回') then m.kg when m.action in ('分装','领用','批准报损') then -m.kg else 0 end delta,
    case when m.action='申请报损' and not exists(select from bulk_moves d where d.request=m.operation) then m.kg else 0 end held,
    case when m.action='批准报损' then m.kg else 0 end loss
   from bulk_moves m
   union all select source,destination,kg,0,0 from bulk_moves where action='分装'
 ) x group by source,vessel;

-- Both pending and confirmed reports consume stock. Reversals recalculate from the original records.
create view bulk_lines as
 select u.source,u.batch,n.issued,r.used,n.issued-r.used remaining
 from bulk_uses u join bulk_lots l using(source)
 cross join lateral (select coalesce(sum(case when action='领用' then kg else -kg end),0) issued
   from bulk_moves where batch=u.batch) n
 cross join lateral (select coalesce(sum(qty*l.case_kg),0) used from reports where batch=u.batch and not voided) r;

create view lab_bindings as
 select sample,batch from industry_logs where sample is not null
 union all select sample,source from bulk_moves where sample is not null;

create view bulk_windows as
 select l.*,coalesce(e.until_at,l.expires) deadline,r.sample,r.operation pending,r.phase,r.code,
   exists(select from bulk_moves m join lab_board s on s.operation=m.sample
          where m.source=l.source and s.phase in ('隔离','已拒绝')) failed
 from bulk_lots l
 left join lateral(select until_at from bulk_moves where source=l.source and action='批准延期'
                   order by revision desc limit 1) e on true
 left join lateral(select m.operation,m.sample,s.phase,s.code from bulk_moves m join lab_board s on s.operation=m.sample
                   where m.source=l.source and not exists(select from bulk_moves a where a.request=m.operation)
                   order by m.revision desc limit 1) r on true;

create or replace view industry_current as
 select k.batch,coalesce(src.bulk,k.bulk) bulk,d.rehearsal,d.industry,d.revision,d.line,d.product,d.plan,
   c.vessel,c.targets,f.operation is not null first_ok,
   h.code bulk_code,case when exists(select from bulk_moves m join lab_board s on s.operation=m.sample
      where m.source=u.source and (s.phase in ('隔离','已拒绝') or
        (s.phase<>'终审通过' and (exists(select from bulk_moves d where d.request=m.operation)
           or exists(select from lab_events e where e.sample=m.sample and e.progress->>'phase' in ('隔离','已拒绝'))))))
     then '隔离' else h.phase end bulk_phase,g.code final_code,g.phase final_phase
 from industry_batches k join industry_versions d on d.operation=k.publication
 left join bulk_uses u on u.batch=k.batch
 left join industry_batches src on src.batch=u.source
 left join industry_logs c on c.batch=k.batch and c.action='清场'
 left join industry_logs f on f.batch=k.batch and f.action='首件'
 left join industry_logs a on a.batch=coalesce(u.source,k.batch) and a.action='半成品'
 left join lab_board h on h.operation=a.sample
 left join industry_logs z on z.batch=k.batch and z.action='成品'
 left join lab_board g on g.operation=z.sample;

create view bulk_ready as
 select r.*,false retest from industry_ready r
 union all
 select i.rehearsal,i.line,i.product,i.industry,i.batch,'到期复检',i.bulk,(i.plan->>'bulk')::uuid,true
 from bulk_windows l join industry_current i on i.batch=l.source
 where l.deadline<=clock_timestamp() and l.pending is null and i.bulk_phase='终审通过'
 and (exists(select from bulk_bins where source=l.source and kg>0)
   or exists(select from bulk_lines where source=l.source and remaining>0));

alter table process_records drop constraint process_records_action_check;
alter table process_records add constraint process_records_action_check
 check(action in ('开始','记录','完成','复核','退回','继承料体'));
create or replace function input_tree(process_batch text) returns table(lot text) language sql stable as $$
 with used as (
   select distinct i.lot from active_inputs i where i.batch=process_batch
   union select i.lot from bulk_uses u join active_inputs i on i.batch=u.source
     join lots l on l.code=i.lot join materials m on m.code=l.material
     where u.batch=process_batch and u.source<>u.batch and m.kind<>'包材'
 )
 select u.lot from used u union select a.ancestor from used u join wip_ancestors a on a.lot=u.lot
$$;

-- A mixing-only order need not consume the filling line's packaging.
create function bulk_missing_raw(p text) returns boolean language sql stable as $$
 select not exists(select from batch_usage where batch=p and kind<>'包材')
   or exists(select from batch_usage where batch=p and kind<>'包材' and net<=0)
   or exists(select from input_tree(p) i join wip_lots w on w.lot=i.lot join batch_usage u on u.batch=w.batch where u.net<=0)
$$;
alter function missing_net_input(text) rename to missing_before_bulk;
create function missing_net_input(process_batch text) returns boolean language sql stable as $$
 select case when u.batch is null then missing_before_bulk(process_batch) else
   bulk_missing_raw(u.source) or exists(select from batch_usage where batch=u.batch and kind='包材' and net<=0)
   or not exists(select from bulk_lines where batch=u.batch and issued>0) end
 from (values(process_batch)) x(code) left join bulk_uses u on u.batch=x.code and u.source<>u.batch
$$;

alter function ebr_gaps(text) rename to ebr_gaps_before_bulk;
create function ebr_gaps(p text) returns text[] language sql stable as $$
 select case when u.batch is null then g.gaps
   when u.batch=u.source and exists(select from batches b where b.code=p and state='料体完工' and b.closed is not null) then
     array(select reason from unnest(g.gaps) reason where reason not in
       ('生产未结批或无产量','缺少质检放行记录','清场或首件凭证不完整','料体或成品检验未通过')
          and (reason<>'必需物料净耗不足' or bulk_missing_raw(p)))
     || array_remove(array[
       case when not exists(select from industry_logs l where l.batch=p and l.action='清场'
         and l.vessel is not null and l.photo is not null and l.evidence->>'sha256'=encode(sha256(l.photo),'hex'))
         then '清场凭证不完整' end,
       case when not exists(select from industry_current i where i.batch=p and i.bulk_phase='终审通过')
         then '料体检验未通过' end,
       case when u.remaining<>0 or exists(select from bulk_bins b where b.source=p and b.held>0)
         then '料体未核清' end],null)
   else
   (case when u.source<>u.batch and not missing_net_input(p) then array_remove(g.gaps,'必需物料净耗不足') else g.gaps end)
   || array_remove(array[case when u.remaining<>0 then '料体未核清' end],null) end
 from (select ebr_gaps_before_bulk(p) gaps) g left join bulk_lines u on u.batch=p
$$;
alter function ebr_facts(text) rename to ebr_facts_before_bulk;
create function ebr_facts(p text) returns table(section text, ts timestamptz, ref text, item jsonb)
language sql stable as $$
 select * from ebr_facts_before_bulk(p)
 union all
 select '料体库存',u.created,'bulk-'||u.batch,jsonb_build_object('来源批次',u.source,'料体批号',i.bulk,'样品',i.bulk_code,
  '料体判定',i.bulk_phase,'每箱千克',l.case_kg,'截止时间',l.deadline,'成品批次',u.batch,'净领用',u.issued,'灌装',u.used,'余量',u.remaining)
 from (select b.*,k.created from bulk_lines b join bulk_uses k using(batch,source)) u
 join industry_current i on i.batch=u.source join bulk_windows l on l.source=u.source where u.batch=p
 union all
 select '料体库存',m.created,m.operation::text,jsonb_strip_nulls(jsonb_build_object('来源批次',m.source,'成品批次',m.batch,
   '动作',m.action,'容器',m.vessel,'目标容器',m.destination,'千克',m.kg,'人员',m.actor,'说明',m.note,'申请',m.request,'新期限',m.until_at,'复检样品',m.sample))
 from bulk_moves m where m.source=p or m.batch=p
$$;
