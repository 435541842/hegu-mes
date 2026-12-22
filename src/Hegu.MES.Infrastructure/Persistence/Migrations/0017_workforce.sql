-- Staff and payroll stay outside terminal state, shared logs and export jobs.
create table hr_employees(
 employee text,revision int check(revision>0),name text not null,unit uuid not null references access_units,
 post text not null,joined date not null,login text references users(login),enabled boolean not null,
 operation text not null unique references events,note text not null,primary key(employee,revision)
);
create view hr_people as select distinct on(e.employee) e.*,u.name department
 from hr_employees e join access_units u on e.unit=u.id order by e.employee,e.revision desc;
create table hr_skills(
 employee text,line int references lines,station text,revision int check(revision>0),grade text not null,
 valid_from date not null,valid_to date not null,evidence text not null,enabled boolean not null,
 operation text not null unique references events,note text not null,
 primary key(employee,line,station,revision),check(valid_to>=valid_from)
);
create view hr_matrix as select distinct on(employee,line,station) * from hr_skills order by employee,line,station,revision desc;
create table hr_shifts(
 employee text,day date,shift text check(shift in ('白班','夜班')),revision int check(revision>0),
 line int not null references lines,station text not null,team text not null,
 name text not null,department text not null,skill int not null,
 starts timestamptz not null,ends timestamptz not null,
 status text not null check(status in ('排班','撤班','出勤','请假','缺勤')),
 arrival timestamptz,departure timestamptz,rest int not null default 0,minutes int not null default 0,
 operation text not null unique references events,note text not null,
 primary key(employee,day,shift,revision),check(starts<ends and rest>=0 and minutes>=0),
 foreign key(employee,line,station,skill) references hr_skills(employee,line,station,revision)
);
create index hr_shift_period on hr_shifts(day,shift,employee,revision desc);
create view hr_current as select distinct on(day,shift,employee) * from hr_shifts order by day,shift,employee,revision desc;
create view hr_stations as select l.id line,trim(split_part(part,'=',1)) station
 from lines l cross join lateral unnest(string_to_array(l.config->>'stations','|')) part;
create view hr_roster as
 select r.*,coalesce(p.enabled and p.joined<=r.day and m.enabled and m.grade in ('独立','带教')
    and r.day between m.valid_from and m.valid_to and r.line=any(u.lines)
    and exists(select from hr_stations s where s.line=r.line and s.station=r.station)
    and r.starts=shift_at(r.day,r.shift='夜班') and r.ends=shift_at(r.day+(r.shift='夜班')::int,r.shift='白班'),false) qualified
 from hr_current r join hr_people p using(employee) join access_units u on u.id=p.unit
 left join hr_matrix m using(employee,line,station);
create table hr_rates(
 employee text,revision int check(revision>0),effective date not null,mode text not null,
 hourly numeric(10,2) not null check(hourly>=0),piece numeric(12,4) not null check(piece>=0),
 operation text not null unique references events,note text not null,primary key(employee,revision)
);
create index hr_rate_dates on hr_rates(employee,effective desc,revision desc);
create table hr_statements(
 begins date,ends date,revision int check(revision>0),operation text not null unique references events,
 signature text not null,details jsonb not null,note text not null,
 primary key(begins,ends,revision),check(ends-begins between 0 and 30)
);
create table hr_exports(
 operation text primary key references events,statement text not null references hr_statements(operation),note text not null
);
do $$
declare tbl text;
begin
 foreach tbl in array array['hr_employees','hr_skills','hr_shifts','hr_rates','hr_statements','hr_exports'] loop
  execute format('create trigger protect_hr before update or delete on %I for each row execute function preserve_audit()',tbl);
  execute format('create trigger keep_hr before truncate on %I for each statement execute function preserve_audit()',tbl);
 end loop;
end $$;

-- A line has one crew per shift. Count each batch's first FQC sample once per group.
create function hr_results(lo date,hi date) returns table(
 day date,shift text,line int,team text,people bigint,minutes bigint,boxes bigint,pending bigint,
 scrap numeric,samples bigint,defects bigint,ended boolean) language sql stable as $$
 with crew as (
  select r.day,r.shift,r.line,r.team,min(r.starts) starts,max(r.ends) ends,
         count(*) filter(where r.minutes>0) people,sum(r.minutes) minutes
  from hr_current r where r.day between lo and hi and r.status<>'撤班' group by 1,2,3,4
 ), per_batch as (
  select c.day,c.shift,c.line,c.team,b.code,
    sum(r.qty) filter(where r.confirmed) boxes,count(*) filter(where not r.confirmed) pending,
    sum(r.scrap_kg) filter(where r.confirmed) scrap,
    count(*) filter(where r.confirmed and r.scrap_kg is null) missing
  from crew c join reports r on r.occurred_at>=c.starts and r.occurred_at<c.ends and not r.voided
  join batches b on b.code=r.batch join orders o on o.code=b.wo and o.line=c.line
  group by 1,2,3,4,5
 )
 select c.day,c.shift,c.line,c.team,c.people,c.minutes,coalesce(sum(b.boxes),0)::bigint,
    coalesce(sum(b.pending),0)::bigint,case when sum(b.missing)=0 then sum(b.scrap) end,
    sum(q.samples)::bigint,sum(q.defects)::bigint,c.ends<=statement_timestamp()
 from crew c left join per_batch b using(day,shift,line,team)
 left join lateral (
   select t.samples,x.defects from q_results x join q_board t using(stage,target)
    where x.stage='FQC' and x.target=b.code and b.boxes>0 order by x.revision limit 1
 ) q on true group by c.day,c.shift,c.line,c.team,c.people,c.minutes,c.ends
$$;
