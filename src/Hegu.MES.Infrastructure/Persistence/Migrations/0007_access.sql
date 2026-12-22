create table access_units(
 id uuid primary key, name text unique not null, parent uuid references access_units,
 lines int[] not null, zones text[] not null, revision int not null default 1
);
create table access_posts(
 id uuid primary key, name text unique not null, supervisor boolean not null default false,
 revision int not null default 1
);
create table access_roles(
 id uuid primary key, name text unique not null, template text not null,
 menus text[] not null, actions text[] not null, enabled boolean not null,
 revision int not null default 1
);
alter table users add column unit_id uuid references access_units;
alter table users add column post_id uuid references access_posts;
create table access_assignments(
 login text references users, role_id uuid references access_roles,
 until_at timestamptz, primary key(login,role_id)
);
create index access_members on access_assignments(role_id,login);
create table access_policy(
 id int primary key check(id=1), minimum int not null check(minimum between 12 and 64),
 attempts int not null check(attempts between 3 and 10),
 lock_minutes int not null check(lock_minutes between 1 and 120), mixed boolean not null,
 revision int not null default 1
);
insert into access_policy values (1,12,5,5,false,1);
create table access_sessions(
 id uuid primary key, login text not null, onsite boolean not null,
 revision text not null, started timestamptz not null default now(),
 seen timestamptz not null default now(), expires timestamptz not null, ended timestamptz
);
create index active_sessions on access_sessions(login,expires) where ended is null;
create view current_access as
 select u.login,u.revision,u.emergency,p.supervisor,d.lines,d.zones,p.name as post,d.name as department,
  (select coalesce(jsonb_agg(jsonb_build_object('id',r.id,'name',r.name,'template',r.template,
      'actions',r.actions,'menus',r.menus,'until',m.until_at) order by r.id),'[]')
    from access_assignments m join access_roles r on r.id=m.role_id
    where m.login=u.login and r.enabled and (m.until_at is null or m.until_at>statement_timestamp())) as roles
 from users u join access_units d on d.id=u.unit_id join access_posts p on p.id=u.post_id
 where u.enabled and u.role_key='custom';
