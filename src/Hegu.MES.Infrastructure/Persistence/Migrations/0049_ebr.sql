-- The production and quality ledgers remain authoritative. Archive pages are immutable.
create table ebr_environment(
 operation uuid primary key, batch text not null references batches(code),
 observed timestamptz not null, point text not null, temperature numeric(6,2) not null,
 humidity numeric(5,2) not null check(humidity between 0 and 100), actor text not null,
 note text not null, created timestamptz not null default clock_timestamp(), signature text not null,
 unique(batch,observed,point)
);
create table ebr_versions(
 batch text references batches(code), version int check(version>0), digest text not null,
 created timestamptz not null default clock_timestamp(), primary key(batch,version)
);
create table ebr_pages(
 batch text, version int, section text, page int check(page>=0), content jsonb not null,
 primary key(batch,version,section,page), foreign key(batch,version) references ebr_versions
);
create table ebr_reviews(
 operation uuid primary key, batch text, version int, step int check(step between 1 and 3),
 state text not null check(state in ('待质审','待终审','退回','已归档')),
 actor text not null,note text not null,created timestamptz not null default clock_timestamp(),signature text not null,
 foreign key(batch,version) references ebr_versions,unique(batch,version,step)
);
create view ebr_status as
 select v.*,r.state,r.step,r.actor,r.created updated,
 (select actor from ebr_reviews x where x.batch=v.batch and x.version=v.version and step=1) author,
 (select actor from ebr_reviews x where x.batch=v.batch and x.version=v.version and step=2) reviewer
 from ebr_versions v join lateral
 (select state,step,actor,created from ebr_reviews where batch=v.batch and version=v.version order by step desc limit 1) r on true;
create function ebr_page_guard() returns trigger language plpgsql as $$
begin
 if exists(select 1 from ebr_reviews where batch=new.batch and version=new.version) then
   raise exception 'record already submitted';
 end if;
 return new;
end $$;
create trigger seal_pages before insert on ebr_pages for each row execute function ebr_page_guard();
do $$
declare t text;
begin
 foreach t in array array['ebr_environment','ebr_versions','ebr_pages','ebr_reviews'] loop
   execute format('create trigger protect_ebr before update or delete on %I for each row execute function preserve_audit()',t);
   execute format('create trigger keep_ebr before truncate on %I for each statement execute function preserve_audit()',t);
 end loop;
end $$;
create index ebr_event_page on events(batch,at,id) where batch is not null;
create index ebr_sop on sop_events(batch,id) where batch is not null;
create index ebr_andon on andon_calls(batch) where batch is not null;
create index ebr_grants on grants(allocation);
create index ebr_labels on printjobs(batch);


create function ebr_event(e events) returns jsonb language sql stable as $$
 select jsonb_build_object('时间',e.at,'动作',e.action,'账号',e.actor,'人员',e.full_name,'设备',e.device,
 '来源设备',e.source_device,'物料批号',e.lot,'数量',e.qty,'说明',e.note,'原单',e.original_id,'流水',e.id,
 '发生时间',case when e.action in ('sync','report') then e.payload->>'occurred' end)
$$;

-- All rows use explicit projections. Never archive event payloads, credential fields or raw photos.
create function ebr_facts(p text) returns table(section text, ts timestamptz, ref text, item jsonb)
language sql stable as $$
with b as (select b.*,o.line,o.parent from batches b join orders o on o.code=b.wo where b.code=p),
inputs as (select lot from input_tree(p)),
tests as (select t.* from q_tasks t where (t.stage in ('IPQC','FQC') and t.target=p) or
    (t.stage='IQC' and t.target in (select lot from inputs)))
select '批次与配方',b.started,'batch',jsonb_build_object(
 '批号',b.code,'工单',b.wo,'父工单',b.parent,'产线',b.line,'产品',b.product,'名称',m.name,'工单版本',b.version,
 '状态',b.state,'开批',b.started,'结批',b.closed,'放行',b.released,'产量',b.qty,'装箱',b.packed,'贴标',b.labeled,
 '留样',b.sample,'发货',b.shipped,'配方清单',b.bom,'生产规则',b.rules,'单位重量',b.unit_weights,
 '工位配置',b.config->'stations','报工方式',b.config->'report','打印方式',b.config->'printing')
from b join products m on m.code=b.product
union all
select '物料平衡',null,u.material,jsonb_build_object('物料',u.material,'名称',u.name,'分类',u.kind,'单位',u.unit,'投料',u.gross,
 '退余',u.returned,'净耗',u.net,'标准',u.standard,'差异',u.variance,'包材损耗率',u.packaging_loss_pct)
from batch_usage u where u.batch=p
union all
select '原料与包材',l.received_at,l.code,jsonb_build_object('批号',l.code,'物料',l.material,'来源批次',w.batch,'采购单',i.po,
 '供应商',l.supplier,'生产日',l.made,'有效期',l.expires,'入库',l.received_at,'来料结论',i.verdict,'检验人',i.inspector,
 '检验时间',i.inspected,'报告',i.report,'冻结',l.frozen,'直接投料',exists(select 1 from active_inputs a where a.batch=p and a.lot=l.code))
from inputs x join lots l on l.code=x.lot left join incoming_lots i on i.lot=x.lot left join wip_lots w on w.lot=x.lot
union all
select '操作流水',e.at,e.id,ebr_event(e)
from events e where e.batch=p
union all
select '报工与授权',e.at,e.id,jsonb_build_object('报工',r.id,'操作人',e.actor,'设备',r.device,'时间',coalesce(r.occurred_at,e.at),'产量',r.qty,
 '已确认',r.confirmed,'已作废',r.voided,'废料千克',r.scrap_kg,'散装千克',r.loose_kg)
from reports r join events e on e.id=r.id where r.batch=p
union all
select '报工与授权',g.issued,g.id,jsonb_build_object('授权',g.id,'账号',g.owner_login,'设备',a.device,'批号',a.lot,
 '发放',g.issued,'截止',g.expires,'剩余',g.qty,'未交账',g.active,'已拦截',g.blocked)
from grants g join allocations a on a.id=g.allocation where a.batch=p
union all
select '工位指导',d.created,d.id::text||k.device,jsonb_build_object('指导书',d.title,'编号',d.id,'版次',d.version,
 '设备',k.device,'工位',d.station,'工序',d.process,'关键步骤',d.steps,'首件',d.first_piece,'资格',d.qualification,'编制',d.author,
 '审批',(select actor from sop_events s where s.doc=d.id and s.batch is null and s.action='批准'),
 '附件摘要',encode(sha256(m.content),'hex'))
from sop_bindings k join sop_docs d on d.id=k.doc left join sop_media m on m.doc=d.id where k.batch=p
union all
select '工位指导',s.created,s.id::text,jsonb_build_object('指导书编号',s.doc,'时间',s.created,'设备',s.device,'人员',s.subject,'动作',s.action,
 '执行人',s.actor,'步骤',s.step,'意见',s.note,'资格凭据',s.skill,'凭证号',s.operation)
from sop_events s where s.batch=p
union all
select '设备与环境',x.observed,x.operation::text,jsonb_build_object('类型','环境实测','测点',x.point,'温度℃',x.temperature,'湿度%RH',x.humidity,
 '测量时间',x.observed,'录入',x.created,'人员',x.actor,'说明',x.note,'记录号',x.operation)
from ebr_environment x where x.batch=p
union all
select '设备与环境',min(s.observed),m.code||':'||s.revision,jsonb_build_object('类型','产线设备采样汇总','设备',m.code,'名称',m.name,
 '点位',i.point,'配置版本',s.revision,'开始',min(s.observed),'结束',max(s.observed),'样本',count(*),
 '最小克重',min(s.grams),'最大克重',max(s.grams),'报警数',count(*) filter(where coalesce(s.fault,'')<>''),'最大累计计数',max(s.total))
from b join machines m on m.line=b.line join io_samples s on s.machine=m.code and s.observed between b.started and coalesce(b.closed,now())
join io_bindings i on i.machine=m.code and i.revision=s.revision group by m.code,m.name,s.revision,i.point
union all
select '设备与环境',s.started,s.code,jsonb_build_object('设备',m.code,'停机单',s.code,'起始',s.started,'结束',s.ended,'原因',s.reason,'维修单',s.ticket)
from b join machines m on m.line=b.line join machine_stops s on s.machine=m.code and s.started<=coalesce(b.closed,now()) and coalesce(s.ended,now())>=b.started
union all
select '质检与整改',i.at,i.id,jsonb_build_object('检查',i.kind,'时间',i.at,'人员',i.actor,'结论',i.status,'说明',i.note,
 '记录号',i.id,'检查数据',i.details,'照片摘要',encode(sha256(x.photo),'hex'),'整改',i.measure,'整改人',i.corrected_by,
 '整改时间',i.corrected_at,'复验号',i.recheck,'原检查',i.previous_id)
from inspection_history i join inspections x on x.id=i.id where i.batch=p
union all
select '质检与整改',t.created,t.stage||t.target,jsonb_build_object('环节',t.stage,'目标',t.target,'项目',t.item,'标准版本',t.version,'判定',t.status,'时间',t.created)
from tests t
union all
select '质检与整改',e.at,r.operation,jsonb_build_object('环节',r.stage,'目标',r.target,'记录号',r.operation,'时间',e.at,
 '人员',e.actor,'实测',r.readings,'缺陷',r.defects,'通过',r.passed,'纠正预防',to_jsonb(c)-'cost')
from tests t join q_results r using(stage,target) join events e on e.id=r.operation left join q_cases c on c.observation=r.operation
union all
select '质检与整改',null,'sample',jsonb_build_object('留样到期',due,'处置单',disposal) from q_samples where target=p
union all
select '异常处置',e.created,e.operation::text,jsonb_build_object('安灯',a.id,'类别',a.kind,'工位',a.station,'说明',a.summary,'动作',e.action,
 '时间',e.created,'人员',e.actor,'处理',e.note,'状态',e.state)
from andon_calls a join andon_events e on e.ticket=a.id where a.batch=p
union all
select '异常处置',e.created,e.operation::text,jsonb_build_object('停线单',c.id,'原因',c.reason,'动作',e.action,'人员',e.actor,'时间',e.created,'说明',e.note)
from line_cases c join line_case_events e on e.ticket=c.id where c.batch=p
union all
select '异常处置',e.created,e.seq::text,jsonb_build_object('冻结单',s.id,'物料批号',s.lot,'原因',s.reason,'动作',e.action,'人员',e.actor,'时间',e.created,'说明',e.note)
from stop_orders s join stop_events e on e.ticket=s.id where s.lot in (select lot from inputs)
union all
select '包装与流向',j.at,j.id,jsonb_build_object('打印单',j.id,'打印机',j.printer,'申请',j.qty,'实打',j.actual,'状态',j.state,'时间',j.at)
from printjobs j where j.batch=p
union all
select '包装与流向',s.at,s.id,jsonb_build_object('发货单',s.slip,'客户',s.customer,'数量',s.qty,'时间',s.at,'人员',e.actor,'流水',s.id)
from shipments s join events e on e.id=s.id where s.batch=p
union all
select '包装与流向',null,w.operation,jsonb_build_object('产出半成品',w.lot,'入库单',w.operation)
from wip_lots w where w.batch=p
union all
select '异常处置',r.opened_at,r.id,jsonb_build_object('召回单',r.id,'状态',r.status,'原因',r.reason,'发起',r.opened_by,'时间',r.opened_at,
 '隔离',r.isolation,'处置',r.last_note,'经办',r.last_by,'更新',r.updated,'流向',r.deliveries)
from recall_summary r where r.batch=p
$$;

-- Hash ordered blocks instead of constructing a single unbounded JSON aggregate.
create function ebr_blocks(p text) returns table(section text,page int,content jsonb)
language sql stable as $$
 select section,n,jsonb_agg(item order by ordinal)
 from (
   select section,ordinal,((ordinal-1)/100)::int n,item from (
     select section,row_number() over(partition by section order by ts nulls last,ref,item) ordinal,
       jsonb_strip_nulls(item) item from ebr_facts(p)
   ) x
 ) y group by section,n
$$;
create function ebr_digest(s text,n int,doc jsonb) returns text language sql immutable as $$
 select encode(sha256(convert_to(jsonb_build_array(s,n,doc)::text,'UTF8')),'hex')
$$;
create function ebr_gaps(p text) returns text[] language sql stable as $$
select array_remove(array[
 case when b.closed is null or b.qty<=0 then '生产未结批或无产量' end,
 case when b.released is null or not exists(select 1 from events where batch=p and action in ('release','releaseWip')) then '缺少质检放行记录' end,
 case when not exists(select 1 from batch_usage where batch=p) or exists(select 1 from batch_usage where batch=p and net<=0)
      or exists(select 1 from input_tree(p) x join wip_lots w on w.lot=x.lot join batch_usage u on u.batch=w.batch where u.net<=0)
      then '必需物料净耗不足' end,
 case when exists(select 1 from input_tree(p) i join lots l on l.code=i.lot where l.frozen or group_frozen(i.lot,false))
      then '来源物料仍处于冻结状态' end,
 case when exists(select 1 from allocations a left join grants g on g.allocation=a.id where a.batch=p and (a.qty>0 or g.active))
      then '有未退物料或未交账授权' end,
 case when b.qty<>(select coalesce(sum(qty),0) from reports where batch=p and confirmed and not voided) or
           exists(select 1 from reports where batch=p and not confirmed and not voided) then '报工未确认或数量不符' end,
 case when b.shipped<>(select coalesce(sum(qty),0) from shipments where batch=p) then '发货数量不符' end,
 case when not (b.rules ? 'wipMaterial') and (b.packed<>b.qty or b.labeled<>b.qty) then '装箱或贴标数量不符' end,
 case when exists(select 1 from open_issues where batch=p) or exists(select 1 from q_tasks where target=p and stage in ('IPQC','FQC') and status<>'合格')
      then '存在未闭环的质检任务' end,
 case when (select count(distinct kind) from inspections where batch=p and passed and
          (kind in ('清场','终检') or (kind='巡检' and details ? 'grams') or (kind='首袋喷码' and not (b.rules ? 'wipMaterial'))))
           <>case when b.rules ? 'wipMaterial' then 3 else 4 end
      or exists(select 1 from inspections where batch=p and (kind in ('清场','首袋喷码') or photo is not null)
         and (photo is null or details->'photoEvidence'->>'sha256' is distinct from encode(sha256(photo),'hex')))
      then '缺少检验记录或照片凭据不完整' end,
 case when exists(select 1 from andon_calls where batch=p and closed is null) or exists(select 1 from line_cases where batch=p and resumed is null)
      or exists(select 1 from recalls where batch=p and status in ('隔离中','召回中')) then '安灯、停线或召回尚未闭环' end,
 case when exists(
   select 1 from sop_bindings k join sop_docs d on d.id=k.doc join events e on e.batch=k.batch
     and k.device=coalesce(e.source_device,e.device)
     and ((e.action in ('feed','sync') and d.process='投料') or (e.action='report' and d.process='报工'))
   where k.batch=p and not exists(select 1 from sop_runs r where r.doc=k.doc and r.batch=p and r.device=k.device
    and r.subject=e.actor and r.state='完成' and r.step=jsonb_array_length(d.steps)))
   then '操作人未完成对应工位指导书' end
 ],null) from batches b where b.code=p
$$;
