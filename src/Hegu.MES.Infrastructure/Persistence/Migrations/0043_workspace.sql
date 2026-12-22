-- Keep the hot set and the history seek independent of archive depth.
create index workspace_history on batches(coalesce(started,'-infinity'::timestamptz) desc,code desc) where state<>'生产中';
create index workspace_status on batches(state,coalesce(started,'-infinity'::timestamptz) desc,code desc);
create index workspace_pending on reports(batch) where not confirmed and not voided;
create index workspace_allocated on allocations(lot) include(batch,qty,reserved) where qty>0 or reserved>0;
create index workspace_issues on inspections(id) include(batch) where not passed;
create index workspace_order_batch on batches(wo,started desc,code desc) include(qty);
