-- Remediation events share the append-only acceptance history and its revision.
alter table launch_history
 drop constraint launch_history_decision_check,
 add constraint launch_history_decision_check check(decision in ('通过','整改','提交复验','复验退回','签核','撤回')),
 add column owner text not null default '',
 add column due timestamptz,
 add column hours integer not null default 0 check(hours between 0 and 720),
 add constraint launch_assignment check(
   (owner='' and due is null and hours=0) or
   (owner<>'' and due is not null and hours>0));
create index launch_unresolved_sop on sop_runs(batch) where state in ('待首件','退回');
create index launch_unresolved_repairs on repair_jobs(ticket) where status<>'已验收';
create index launch_ebr_pending on ebr_reviews(batch,version,step) where state in ('待质审','待终审','退回');
create index launch_unresolved_calls on andon_calls(id) where closed is null;
