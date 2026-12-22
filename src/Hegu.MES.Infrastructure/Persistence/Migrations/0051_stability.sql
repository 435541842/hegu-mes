-- Idle polling must be independent of the number of finished transfers.
create index transfers_waiting on transfers(created,id) where status='排队中';
create index transfers_running on transfers(slot) where status='处理中';
create index transfers_retention on transfers(updated,id)
 where not expired and status not in ('排队中','处理中');
create index transfers_actor_cursor on transfers(actor,role_key,created desc,id desc);
create index launch_signed_report on launch_history(release,rehearsal,seq desc)
 where item='整体验收' and decision='签核';
