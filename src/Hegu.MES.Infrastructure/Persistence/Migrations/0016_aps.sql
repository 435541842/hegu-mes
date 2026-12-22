create table aps_lines(
 line int references lines, revision int check(revision>0), config jsonb not null,
 operation text unique not null references events, primary key(line,revision)
);
create view aps_current as select distinct on(line) * from aps_lines order by line,revision desc;
create table aps_runs(
 revision int primary key check(revision>0),operation text unique not null references events,
 days int not null,urgent text not null,plan jsonb not null,signature text not null,
 resources jsonb not null,published timestamptz not null default clock_timestamp()
);
create table aps_targets(
 code text primary key references orders,due date not null,revision int not null references aps_runs
);
do $$
declare tbl text;
begin
 foreach tbl in array array['aps_lines','aps_runs','aps_targets'] loop
  execute format('create trigger protect_aps before update or delete on %I for each row execute function preserve_audit()',tbl);
  execute format('create trigger keep_aps before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;
create index aps_pending on orders(line,day,code) where state='待开工';
