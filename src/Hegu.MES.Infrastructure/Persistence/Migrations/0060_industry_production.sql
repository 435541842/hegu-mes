-- A plant profile never switches production implicitly. Each approved pair owns a version stream.
create table industry_versions(
 operation uuid primary key, rehearsal boolean not null, line int not null references lines, product text not null references products,
 revision int not null check(revision>0), unique(rehearsal,line,product,revision),
 action text not null check(action in ('提交','发布','撤销','退回')),
 industry text not null check(industry in ('food','cosmetics','household')),
 plan jsonb not null, actor text not null,note text not null,signature text not null,
 created timestamptz not null default clock_timestamp()
);
create index industry_activation_live on industry_versions(rehearsal,line,product,revision desc) where action='发布';
create table industry_batches(
 batch text primary key references process_bindings, publication uuid not null references industry_versions,
 bulk text not null unique, created timestamptz not null default clock_timestamp()
);
create table industry_logs(
 operation uuid primary key, batch text not null references industry_batches,
 action text not null check(action in ('清场','首件','半成品','成品')), unique(batch,action),
 sample uuid unique references lab_samples, vessel text, targets jsonb, photo bytea, evidence jsonb,
 actor text not null, note text not null,signature text not null,created timestamptz not null default clock_timestamp(),
 check((action in ('半成品','成品'))=(sample is not null)),
 check((action in ('清场','首件'))=(photo is not null and evidence is not null)),
 check((action='清场')=(vessel is not null and targets is not null))
);
create index industry_vessel on industry_logs(vessel) where vessel is not null;
do $$
declare t text;
begin
 foreach t in array array['industry_versions','industry_batches','industry_logs'] loop
   execute format('create trigger industry_protect before update or delete on %I for each row execute function preserve_audit()',t);
   execute format('create trigger industry_keep before truncate on %I for each statement execute function preserve_audit()',t);
 end loop;
end $$;
create constraint trigger industry_log_refresh after insert on industry_logs
 deferrable initially deferred for each row execute function touch_version();
create constraint trigger lab_result_refresh after insert on lab_events
 deferrable initially deferred for each row execute function touch_version();
alter table lab_events drop constraint lab_events_action_check;
alter table lab_events add constraint lab_events_action_check
 check(action in ('登记','检验','复测','复核','模拟放行','终审通过','拒绝','处置'));

create view industry_current as
 select k.batch,k.bulk,d.rehearsal,d.industry,d.revision,d.line,d.product,d.plan,
   c.vessel,c.targets,f.operation is not null first_ok,
   h.code bulk_code,h.phase bulk_phase,g.code final_code,g.phase final_phase
 from industry_batches k join industry_versions d on d.operation=k.publication
 left join industry_logs c on c.batch=k.batch and c.action='清场'
 left join industry_logs f on f.batch=k.batch and f.action='首件'
 left join industry_logs a on a.batch=k.batch and a.action='半成品'
 left join lab_board h on h.operation=a.sample
 left join industry_logs z on z.batch=k.batch and z.action='成品'
 left join lab_board g on g.operation=z.sample;

-- An eligible sample references the exact version captured at batch creation, even after a revision.
create view industry_ready as
 select i.rehearsal,i.line,i.product,i.industry,i.batch,
   case when b.state='生产中' then '半成品' else '成品' end stage,
   case when b.state='生产中' then i.bulk else i.batch end lot,
   (case when b.state='生产中' then i.plan->>'bulk' else i.plan->>'final' end)::uuid publication
 from industry_current i join batches b on b.code=i.batch join process_current p on p.batch=i.batch
 where (b.state='生产中' and p.stage->>'name'='灌装' and p.state='待开始' and i.vessel is not null and i.bulk_code is null)
    or (b.state in ('已结批','待放行') and p.state='已完成' and i.first_ok and i.bulk_phase='终审通过' and i.final_code is null);

alter function ebr_gaps(text) rename to ebr_gaps_before_industry;
create function ebr_gaps(p text) returns text[] language sql stable as $$
 select case when i.batch is null then old.gaps else
   array_remove(old.gaps,'缺少检验记录或照片凭据不完整') ||
   array_remove(array[
     case when not i.first_ok or i.vessel is null or exists(select from industry_logs l where l.batch=p
       and photo is not null and evidence->>'sha256' is distinct from encode(sha256(photo),'hex'))
       then '清场或首件凭证不完整' end,
     case when i.bulk_phase is distinct from '终审通过' or i.final_phase is distinct from '终审通过'
       then '料体或成品检验未通过' end],null) end
 from (select ebr_gaps_before_industry(p) gaps) old left join industry_current i on i.batch=p
$$;
alter function ebr_facts(text) rename to ebr_facts_before_industry;
create function ebr_facts(p text) returns table(section text, ts timestamptz, ref text, item jsonb)
language sql stable as $$
 select * from ebr_facts_before_industry(p)
 union all
 select '行业生产',k.created,d.operation::text,jsonb_build_object('行业',d.industry,'料体批号',k.bulk,'启用版本',d.revision,
   '审批人',d.actor,'审批时间',d.created,'依据',d.note,'方案',d.plan)
 from industry_batches k join industry_versions d on d.operation=k.publication where k.batch=p
 union all
 select '行业生产',l.created,l.operation::text,jsonb_strip_nulls(jsonb_build_object('动作',l.action,'人员',l.actor,
   '说明',l.note,'容器',l.vessel,'配料目标',l.targets,'照片凭证',l.evidence,'样品',s.code,'批号',s.lot,
   '留样位置',s.location,'数量',s.quantity,'单位',s.unit,'标准',v.protocol,'版本',v.version))
 from industry_logs l left join lab_samples s on s.operation=l.sample left join lab_standards v on v.operation=s.publication where l.batch=p
 union all
 select '行业生产',e.created,e.operation::text,jsonb_build_object('阶段',l.action,'样品',s.code,'动作',e.action,'人员',e.actor,
   '说明',e.note,'判定',e.progress->>'phase','结果',e.reading)
 from industry_logs l join lab_samples s on s.operation=l.sample join lab_events e on e.sample=s.operation where l.batch=p
$$;
