-- Only read-side acceleration. No questions, model inputs or suggested actions are persisted.
create index decision_usage_time on events(at) include(lot,qty,action)
  where action in ('feed','sync','correct','reconcile','remainder','undoFeed');
create index decision_repairs on repair_jobs(machine,created);

