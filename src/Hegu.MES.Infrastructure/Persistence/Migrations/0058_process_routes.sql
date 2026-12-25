-- One immutable stream per (line, product). Approval copies the exact reviewed snapshot.
create table process_versions(
 operation uuid primary key, line int not null references lines, product text not null references products,
 revision int not null check(revision>0), version int not null check(version>0), unique(line,product,revision),
 action text not null check(action in ('提交','发布','退回','撤销')), retire boolean not null,
 route jsonb not null, recipe jsonb not null, actor text not null, note text not null, signature text not null,
 created timestamptz not null default clock_timestamp()
);
create index process_live_idx on process_versions(line,product,revision desc) where action='发布';
create table process_bindings(
 batch text primary key references batches, publication uuid not null references process_versions,
 created timestamptz not null default clock_timestamp()
);
create table process_records(
 operation uuid primary key, batch text not null references process_bindings,
 revision int not null check(revision>0), unique(batch,revision),
 step int not null check(step>0), position int not null check(position>0),
 action text not null check(action in ('开始','记录','完成','复核','退回')),
 state text not null check(state in ('待开始','执行中','合格','超限','待复核','已复核','已完成')),
 readings jsonb not null, actor text not null, device text not null, note text not null, signature text not null,
 created timestamptz not null default clock_timestamp()
);
create index process_stage on process_records(batch,step,action,revision desc);
do $$
declare t text;
begin
 foreach t in array array['process_versions','process_bindings','process_records'] loop
   execute format('create trigger process_protect before update or delete on %I for each row execute function preserve_audit()',t);
   execute format('create trigger process_keep before truncate on %I for each statement execute function preserve_audit()',t);
 end loop;
end $$;

create view process_current as
 select k.batch,d.line,d.product,d.version,d.route,d.operation publication,
   coalesce(e.revision,0) revision,coalesce(e.position,1) position,coalesce(e.state,'待开始') state,
   d.route->'steps'->coalesce(e.position-1,0) stage
 from process_bindings k join process_versions d on d.operation=k.publication
 left join lateral (select revision,position,state from process_records where batch=k.batch order by revision desc limit 1) e on true;

-- Old EBR pages remain sealed. New live records and future snapshots share the same source.
alter function ebr_facts(text) rename to ebr_facts_before_process;
create function ebr_facts(p text) returns table(section text, ts timestamptz, ref text, item jsonb)
language sql stable as $$
 select * from ebr_facts_before_process(p)
 union all
 select '工艺参数',k.created,d.operation::text,jsonb_build_object(
   '路线',d.route->>'name','版本',d.version,'发布人',d.actor,'发布时间',d.created,'发布凭证',d.operation)
 from process_bindings k join process_versions d on d.operation=k.publication where k.batch=p
 union all
 select '工艺参数',r.created,r.operation::text,jsonb_build_object(
   '序号',r.revision,'工序',r.step,'名称',d.route->'steps'->(r.step-1)->>'name',
   '动作',r.action,'结果',r.state,'参数',r.readings,'设备',r.device,'人员',r.actor,'时间',r.created,
   '说明',r.note,'凭证',r.operation,'工序要求',case when r.action='开始' then d.route->'steps'->(r.step-1) end)
 from process_records r join process_bindings k on k.batch=r.batch join process_versions d on d.operation=k.publication
 where r.batch=p
$$;
