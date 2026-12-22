create table audit_policy(
 id int primary key check(id=1),approval boolean not null default false,
 threshold int not null default 5 check(threshold between 3 and 30),
 retention int not null default 90 check(retention between 7 and 3650),
 revision int not null default 1
);
insert into audit_policy(id) values(1);
create table audit_trail(
 id bigint generated always as identity primary key, at timestamptz not null default clock_timestamp(),
 actor text not null, kind text not null, subject text not null, target text not null default '',
 previous jsonb, current_value jsonb, status int, onsite boolean, trace text, reason text
);
create index audit_by_kind on audit_trail(kind,id desc);
create index audit_by_time on audit_trail(at desc);
create index audit_by_actor on audit_trail(actor,id desc);
create table audit_reviews(
 event_id bigint primary key references audit_trail(id), reviewer text not null,
 at timestamptz not null default now(), note text not null
);
create table audit_archives(
 id uuid primary key default gen_random_uuid(), at timestamptz not null default now(),
 actor text not null, total int not null, digest text not null, records jsonb not null
);
create table audit_members(
 event_id bigint primary key references audit_trail(id), archive uuid not null references audit_archives(id)
);
create index audit_archive_items on audit_members(archive,event_id);
create table export_permits(
 id uuid primary key default gen_random_uuid(), actor text not null, actor_version text not null,
 subject text not null, fingerprint text not null, requested timestamptz not null default now(),
 state text not null default '待审批' check(state in ('待审批','已驳回','已批准','已过期')),
 reviewer text, reviewed timestamptz, reason text,
 check (reviewer is null or reviewer<>actor)
);
create index export_lookup on export_permits(actor,fingerprint,requested desc);
create unique index export_once on export_permits(actor,actor_version,fingerprint) where state='待审批';
create index export_waiting on export_permits(state,requested desc);

create function audit_immutable() returns trigger language plpgsql as $$
begin
 raise exception 'audit records are immutable' using errcode='42501';
end $$;
do $$
declare t text;
begin
 foreach t in array array['audit_trail','audit_reviews','audit_archives','audit_members'] loop
  execute format('create trigger audit_protect before update or delete or truncate on %I for each statement execute function audit_immutable()',t);
 end loop;
end $$;

create function audit_mask(v text) returns text language sql immutable strict as $$
 select regexp_replace(regexp_replace(regexp_replace(v,
    '[[:alnum:]._%+-]+@[[:alnum:].-]+[.][[:alpha:]]{2,}','[邮箱已隐藏]','g'),
    '[0-9]{17}[0-9Xx]','[证件已隐藏]','g'),'1[3-9][0-9]{9}','[手机已隐藏]','g')
$$;
create function audit_login() returns trigger language plpgsql as $$
begin
 insert into audit_trail(actor,kind,subject,onsite,status)
 values(new.login,'登录',new.outcome,new.onsite,case when new.outcome='登录失败' then 401 else 200 end);
 return new;
end $$;
create trigger audit_signin after insert on access_log for each row execute function audit_login();

-- Only explicitly selected attributes may enter before/after snapshots.
create function audit_fields() returns trigger language plpgsql as $$
declare
 a jsonb=to_jsonb(old); b jsonb=to_jsonb(new); prior jsonb='{}'; after_value jsonb='{}';
 k text; who text=nullif(current_setting('mes.audit_actor',true),'');
begin
 foreach k in array string_to_array(tg_argv[1],',') loop
  if a->k is distinct from b->k then
   prior=prior||jsonb_build_object(k,a->k);
   after_value=after_value||jsonb_build_object(k,b->k);
  end if;
 end loop;
 if tg_table_name='users' and tg_op='UPDATE' and a->'hash' is distinct from b->'hash' then
  after_value=after_value||'{"credential":"已重置"}'::jsonb;
 end if;
 if prior='{}' and after_value='{}' then return null; end if;
 insert into audit_trail(actor,kind,subject,target,previous,current_value)
 values(coalesce(who,'系统'),'变更',tg_table_name||' · '||tg_op,
   coalesce(b->>tg_argv[0],a->>tg_argv[0],''),prior,after_value);
 return null;
end $$;
create trigger audit_users after insert or update or delete on users for each row execute function audit_fields('login','role_key,enabled,emergency,unit_id,post_id,revision');
create trigger audit_policy_changes after update on audit_policy for each row execute function audit_fields('id','approval,threshold,retention,revision');
create trigger audit_password_rules after update on access_policy for each row execute function audit_fields('id','minimum,attempts,lock_minutes,mixed');
create trigger audit_roles after insert or update or delete on access_roles for each row execute function audit_fields('id','template,menus,actions,enabled,revision');
create trigger audit_units after insert or update or delete on access_units for each row execute function audit_fields('id','parent,lines,zones,revision');
create trigger audit_posts after insert or update or delete on access_posts for each row execute function audit_fields('id','supervisor,revision');
create trigger audit_grants after insert or update or delete on access_assignments for each row execute function audit_fields('login','role_id,until_at');
create trigger audit_settings after update on settings for each row execute function audit_fields('id','offline_minutes,supervisor_enabled');
create trigger audit_orders after update on orders for each row execute function audit_fields('code','line,plan,day,product,state,version');
create trigger audit_batch after update of state on batches for each row execute function audit_fields('code','state,released');
create trigger audit_stock after update of frozen,zone on lots for each row execute function audit_fields('code','frozen,zone');
create trigger audit_reports after insert or update or delete on report_designs for each row execute function audit_fields('id','revision,role_key');
create trigger audit_permits after insert or update on export_permits for each row execute function audit_fields('id','actor,subject,state,reviewer');

-- The whole document is hashed with a canonical UTC timestamp, independent of restore session time zone.
create function audit_record(t audit_trail) returns jsonb language sql stable as $$
 select to_jsonb(t)||jsonb_build_object('at',to_char(t.at at time zone 'UTC','YYYY-MM-DD"T"HH24:MI:SS.US"Z"'))
$$;
create function audit_hash(v jsonb) returns text language sql immutable strict as $$
 select encode(sha256(convert_to(v::text,'UTF8')),'hex')
$$;
