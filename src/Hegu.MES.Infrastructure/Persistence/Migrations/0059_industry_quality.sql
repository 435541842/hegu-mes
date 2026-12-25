-- Lab evidence is separate from production batches, releases and inventory.
create table lab_standards(
 operation uuid primary key, rehearsal boolean not null, industry text not null,
 item text not null, stage text not null, revision int not null check(revision>0), version int not null check(version>0),
 action text not null check(action in ('提交','发布','退回','撤销')), retire boolean not null,
 protocol jsonb not null, actor text not null, note text not null, signature text not null,
 created timestamptz not null default clock_timestamp(),
 unique(rehearsal,industry,item,stage,revision)
);
create index lab_publications on lab_standards(rehearsal,industry,item,stage,revision desc) where action='发布';
create view lab_live as
 select distinct on(rehearsal,industry,item,stage) * from lab_standards
 where action='发布' order by rehearsal,industry,item,stage,revision desc;
create table lab_samples(
 operation uuid primary key, rehearsal boolean not null, code text not null, line int not null references lines,
 publication uuid not null references lab_standards, lot text not null, location text not null,
 quantity numeric(16,6) not null check(quantity>0), unit text not null, actor text not null, note text not null,
 created timestamptz not null default clock_timestamp(), unique(rehearsal,code)
);
create index lab_lines on lab_samples(rehearsal,line,created desc);
create table lab_events(
 operation uuid primary key, sample uuid not null references lab_samples,
 revision int not null check(revision>0), action text not null check(action in ('登记','检验','复测','复核','模拟放行','拒绝','处置')),
 reading jsonb, progress jsonb not null, due timestamptz, actor text not null, note text not null,
 signature text not null, created timestamptz not null default clock_timestamp(), unique(sample,revision)
);
create index lab_measurements on lab_events(sample,actor) where reading is not null;
create view lab_board as
 select s.*,p.industry,p.item,p.stage,p.version,p.protocol,
   s.created+(p.protocol->>'keepDays')::integer*interval '24 hours' expires,
   e.revision,e.progress,e.progress->>'phase' phase,(e.progress->>'disposed')::boolean disposed,
   e.due,e.created updated
 from lab_samples s join lab_standards p on p.operation=s.publication
 join lateral (select * from lab_events where sample=s.operation order by revision desc limit 1) e on true;
do $$
declare t text;
begin
 foreach t in array array['lab_standards','lab_samples','lab_events'] loop
   execute format('create trigger lab_protect before update or delete on %I for each row execute function preserve_audit()',t);
   execute format('create trigger lab_keep before truncate on %I for each statement execute function preserve_audit()',t);
 end loop;
end $$;
