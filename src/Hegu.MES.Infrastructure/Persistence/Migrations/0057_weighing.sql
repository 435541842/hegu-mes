create table measure_policies(
 material text references materials(code), revision integer check(revision>0),
 operation uuid not null unique, actor text not null, tolerance numeric(6,3) not null check(tolerance>=0 and tolerance<100),
 piece text not null, units integer not null check(units>=0), note text not null,
 created timestamptz not null default clock_timestamp(), primary key(material,revision)
);
create table weighings(
 operation text primary key references events(id) deferrable initially deferred,
 material text not null references materials(code), machine text, sample uuid, observed timestamptz,
 evidence jsonb not null, created timestamptz not null default clock_timestamp(),
 foreign key(machine,sample) references io_samples(machine,id),
 check((machine is null)=(sample is null) and (sample is null)=(observed is null)),
 unique(machine,sample)
);
create trigger protect_measures before update or delete on measure_policies for each row execute function preserve_audit();
create trigger keep_measures before truncate on measure_policies for each statement execute function preserve_audit();
create trigger protect_weighings before update or delete on weighings for each row execute function preserve_audit();
create trigger keep_weighings before truncate on weighings for each statement execute function preserve_audit();
