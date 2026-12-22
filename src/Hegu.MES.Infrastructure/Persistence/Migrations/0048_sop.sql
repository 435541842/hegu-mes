create table sop_docs(
 id bigint generated always as identity primary key,line int not null references lines(id),station text not null,
 product text not null references products(code),process text not null check(process in ('投料','报工')),
 version int not null,recipe jsonb not null,title text not null,steps jsonb not null,
 qualification boolean not null,first_piece boolean not null,withdraw boolean not null,
 author text not null,created timestamptz not null default clock_timestamp(),
 unique(line,station,product,process,version)
);
create table sop_media(
 doc bigint primary key references sop_docs(id),mime text not null,content bytea not null,
 check(octet_length(content) between 1 and 12582912)
);
create table sop_events(
 id bigint generated always as identity primary key,operation uuid unique not null,signature text not null,
 doc bigint not null references sop_docs(id),action text not null,actor text not null,subject text not null,
 batch text references batches(code),device text not null,revision int not null,step int not null,
 note text not null,skill text,created timestamptz not null default clock_timestamp()
);
create index sop_activity on sop_events(doc,id desc);
create unique index sop_lifecycle on sop_events(doc,revision) where batch is null;
create unique index sop_evidence on sop_events(doc,batch,device,subject,revision) where batch is not null;
create view sop_library as
 select d.*,e.action status,e.revision,e.note, a.mime,octet_length(a.content) bytes
 from sop_docs d join lateral (
   select action,revision,note from sop_events where doc=d.id and batch is null order by revision desc limit 1
 ) e on true left join sop_media a on a.doc=d.id;
create view sop_published as
 select distinct on(line,station,product,process) * from sop_library where status='批准'
 order by line,station,product,process,version desc;
create table sop_bindings(
 batch text references batches(code),doc bigint references sop_docs(id),device text,
 primary key(batch,device,doc)
);
create index sop_bound on sop_bindings(doc,batch);
create table sop_runs(
 batch text,device text,doc bigint,subject text,stamp text not null,revision int not null,step int not null,
 state text not null check (state in ('执行中','待首件','退回','完成')),updated timestamptz not null default clock_timestamp(),
 primary key(batch,device,doc,subject), foreign key(batch,device,doc) references sop_bindings
);
create index sop_first on sop_runs(doc,batch) where state='待首件';
do $$
declare tbl text;
begin
 foreach tbl in array array['sop_docs','sop_media','sop_events','sop_bindings'] loop
   execute format('create trigger protect_sop before update or delete on %I for each row execute function preserve_audit()',tbl);
   execute format('create trigger keep_sop before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;
create function sop_recipe(bom text[],rules jsonb) returns jsonb language sql immutable as $$
 select jsonb_build_object('bom',bom,'rates',rules->'rates','plm',rules->'plmVersion')
$$;
create function sop_skill(person text,area int,post_name text)
returns table(evidence text,expires timestamptz) language sql stable as $$
 select k.operation,(k.valid_to+1)::timestamptz
 from hr_people h join hr_matrix k using(employee) join access_units u on h.unit=u.id
 where h.login=person and h.enabled and h.joined<=current_date and area=any(u.lines)
   and k.line=area and k.station=post_name and k.enabled and k.grade in ('独立','带教')
   and current_date between k.valid_from and k.valid_to limit 1
$$;
