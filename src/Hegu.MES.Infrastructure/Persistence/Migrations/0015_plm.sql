-- Released recipes live in products. The approval trail and design inputs never change.
create table plm_facts(
 material text references materials, version int check(version>0),
 nutrients jsonb not null, allergens text[] not null, evidence text not null,
 operation text not null unique references events, primary key(material,version)
);
create view plm_food as select distinct on(material) * from plm_facts order by material,version desc;

create table plm_designs(
 product text, version int check(version>0), name text not null, packaging text not null,
 packs int not null check(packs>0), grams numeric not null check(grams>0), life int not null check(life>0),
 process text not null, previous jsonb, components jsonb not null, estimate jsonb not null,
 operation text not null unique references events, primary key(product,version)
);
create table plm_steps(
 product text,version int,revision int check(revision>0),status text not null,
 operation text not null references events, trial text unique, input_kg numeric, output_kg numeric,
 impact jsonb, primary key(product,version,revision),foreign key(product,version) references plm_designs,
 check((trial is null and input_kg is null and output_kg is null) or
       (trial is not null and input_kg is not null and input_kg>0 and output_kg is not null and output_kg>=0))
);
create index plm_step_latest on plm_steps(product,version,revision desc);
create index plm_jobs on orders(product,state) where state in ('待开工','生产中');
create index plm_batches on batches(product,started desc);
create view plm_catalog as
 select d.*,s.revision,s.status,e.actor author,e.at created,e.note reason,changed.at updated
 from plm_designs d join lateral (
   select revision,status,operation from plm_steps h where h.product=d.product and h.version=d.version
   order by revision desc limit 1
 ) s on true join events e on e.id=d.operation join events changed on changed.id=s.operation;

create view plm_materials as
 select m.code,m.name,m.kind,m.unit,m.kg,f.version,f.nutrients,f.allergens,f.evidence,c.price,c.revision price_version
 from materials m left join plm_food f on m.code=f.material
 left join current_cost_inputs c on c.kind='标准价' and c.target=m.code;

create trigger protect_plm_facts before update or delete on plm_facts for each row execute function preserve_audit();
create trigger keep_plm_facts before truncate on plm_facts for each statement execute function preserve_audit();
create trigger protect_plm_designs before update or delete on plm_designs for each row execute function preserve_audit();
create trigger keep_plm_designs before truncate on plm_designs for each statement execute function preserve_audit();
create trigger protect_plm_steps before update or delete on plm_steps for each row execute function preserve_audit();
create trigger keep_plm_steps before truncate on plm_steps for each statement execute function preserve_audit();
