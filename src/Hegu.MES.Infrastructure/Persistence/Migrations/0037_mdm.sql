-- Local keys keep their original semantics. Only approved mappings participate in resolution.
create table mdm_requests(
 id uuid primary key,actor text not null,note text not null,operation text not null,
 entries jsonb not null,created timestamptz not null default clock_timestamp()
);
create table mdm_decisions(
 id uuid primary key references mdm_requests,actor text not null,approved boolean not null,
 note text not null,decided timestamptz not null default clock_timestamp()
);
create table mdm_versions(
 kind text not null check(kind in ('物料','产品','客户','供应商')),code text not null,version int not null,
 name text not null,category text not null,local text not null,redirect text not null default '',
 ticket uuid not null,actor text not null,origin text not null default '',upstream int not null default 0,
 published timestamptz not null default clock_timestamp(),primary key(kind,code,version),
 check(version>0 and code<>redirect)
);
create table mdm_current(
 kind text,code text,version int not null,local text not null,primary key(kind,code),
 foreign key(kind,code,version) references mdm_versions
);
create unique index mdm_one_mapping on mdm_current(kind,local) where local<>'';
create view mdm_live as select v.* from mdm_current c join mdm_versions v using(kind,code,version);
create table mdm_distribution(
 id uuid primary key,destination text not null references group_nodes(code),kind text not null,code text not null,
 version int not null,actor text not null,note text not null,sent timestamptz not null default clock_timestamp(),
 foreign key(kind,code,version) references mdm_versions
);
create table mdm_receipts(
 id uuid primary key references mdm_distribution,accepted boolean not null,actor text not null,
 note text not null,received timestamptz not null default clock_timestamp()
);
create index mdm_delivery_version on mdm_distribution(destination,kind,code,version);
create index mdm_inbox on mdm_distribution(destination,sent desc);
create index mdm_recent on mdm_requests(created desc);
do $$
declare t text;
begin
 foreach t in array array['mdm_requests','mdm_decisions','mdm_versions','mdm_distribution','mdm_receipts'] loop
  execute format('create trigger mdm_history before update or delete or truncate on %I for each statement execute function audit_immutable()',t);
 end loop;
end $$;

-- Deliberately omit contact details, formula parameters, prices and credit.
create view mdm_sources as
 select '物料'::text kind,code local,name,kind||' / '||unit category,
   case when kind<>'包材' and kg is null then '缺单位净重' else '' end issue from materials
 union all select '产品',code,name,'成品',case when cardinality(bom)=0 then '缺配方' when rules->>'plmStopped'='true' then '配方停用' else '' end from products
 union all select '客户',name,name,'客户',case when not enabled then '客户停用' when trim(address)='' then '缺地址' else '' end from customers
 union all select '供应商',supplier,supplier,'供应商',case when not enabled then '供应商停用' when valid<current_date then '资质过期' when trim(certificate)='' then '缺资质' else '' end from vendors
 union all select p.kind,p.name,p.name,p.kind,'仅基础客商档案' from partners p
 where case p.kind when '客户' then not exists(select from customers c where c.name=p.name)
     else not exists(select from vendors v where v.supplier=p.name) end;

create view mdm_quality as
 with base as (
  select coalesce(v.kind,s.kind) kind,coalesce(v.local,s.local) local,coalesce(v.code,'') code,
    coalesce(v.version,0) version,coalesce(v.name,s.name) name,coalesce(v.category,s.category) category,
    coalesce(v.redirect,'') redirect,coalesce(s.name,'') original,coalesce(v.origin,'') origin,
    case when s.local is null then '未关联本厂档案' else s.issue end issue
  from mdm_live v full join mdm_sources s on v.kind=s.kind and v.local=s.local
 ), keyed as (
  select *,lower(regexp_replace(normalize(name,NFKC),'[[:space:]·_-]+','','g')) fingerprint from base
 ), counts as (
  select *,count(*) filter(where redirect='') over(partition by kind,fingerprint)::int peers from keyed
 )
 select *,100-(case when version=0 then 30 else 0 end)-(case when issue<>'' then 30 else 0 end)
    -(case when peers>1 and redirect='' then 40 else 0 end) score from counts;

