namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;

static class WorkforceQuery
{
    public static async Task<object> Read(NpgsqlDataSource source,Staff staff,string menu,string section,
        DateOnly? from,DateOnly? to,string key,string query,int page,CancellationToken ct)
    {
        if(page is <0 or >100000 || query.Length>80 || key.Length>100)throw new Rule("查询条件无效");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        if(staff.Role=="custom")
        {
            var profile=await ScopedAccess.Load(db,staff);
            if(!profile.Roles.Any(r=>r.Menus.Contains(menu)))throw AccessProfile.Denied();
            if(section=="export")profile.Authorize("hrExport",DateTimeOffset.UtcNow);
        }
        else if(staff.Role!="admin" && !(menu=="hr" && staff.Role=="leader") &&
            !(menu=="performance" && staff.Role is "viewer" or "leader"))throw AccessProfile.Denied();
        var today=DateOnly.ParseExact(await db.Scalar("select to_char(production_date(now()),'YYYY-MM-DD')"),"yyyy-MM-dd");
        var lo=from??today;
        var hi=to??lo;
        if(lo.Year<1900 || hi<lo || hi.DayNumber-lo.DayNumber>=31)throw new Rule("日期范围限 1 至 31 个生产日");
        var args=new {lo,hi,key,actor=staff.Login,skip=page*30,q=query.Trim().ToLowerInvariant()};
        if(menu=="payroll" && section=="preview")return await new Workforce(db).Preview(lo,hi);
        if(menu=="payroll" && section is "detail" or "export")
        {
            var row=await db.Get("""
              select s.*,e.actor,e.at,(select max(revision) from hr_statements where begins=s.begins and ends=s.ends) latest
                from hr_statements s join events e on e.id=s.operation
                where s.operation=case when @export then (select x.statement from hr_exports x join events a on x.operation=a.id
                 where x.operation=@key and a.actor=@actor) else @key end
              """,new {key,actor=staff.Login,export=section=="export"});
            var now=await new Workforce(db).Preview(DateOnly.Parse(row.Str("begins")),DateOnly.Parse(row.Str("ends")));
            row["changed"]=row.Str("signature")!=now.Token;
            return row;
        }
        var sql=(menu,section) switch
        {
            ("hr","people")=>"""
                select * from hr_people where strpos(lower(concat_ws(' ',employee,name,department,post,login)),@q)>0 order by employee
                """,
            ("hr","skills")=>"""
                select m.*,p.name from hr_matrix m join hr_people p using(employee)
                 where strpos(lower(concat_ws(' ',m.employee,p.name,m.station,m.evidence)),@q)>0
                 order by m.enabled desc,m.valid_to,m.employee,m.line,m.station
                """,
            ("hr","roster")=>"""
                select r.*,to_char(starts,'YYYY-MM-DD"T"HH24:MI') begin_time,to_char(ends,'YYYY-MM-DD"T"HH24:MI') end_time,
                  to_char(arrival,'YYYY-MM-DD"T"HH24:MI') in_time,to_char(departure,'YYYY-MM-DD"T"HH24:MI') out_time
                from hr_roster r where day between @lo and @hi
                 and strpos(lower(concat_ws(' ',employee,name,team,station,shift,status)),@q)>0
                 order by day desc,line,starts,employee
                """,
            ("hr","history")=>"""
                select r.*,e.actor,e.at from hr_shifts r join events e on e.id=r.operation where day between @lo and @hi
                 and strpos(lower(concat_ws(' ',employee,name,team,station,shift,status)),@q)>0
                 order by e.at desc,r.operation
                """,
            ("performance","teams")=>"""
                select *,round(100.0*(samples-defects)/nullif(samples,0),2) pass,
                    round(60.0*boxes/nullif(minutes,0),2) productivity,
                    round(1000.0*scrap/nullif(boxes,0),2) loss
                from hr_results(@lo,@hi) where strpos(lower(concat_ws(' ',line,team,shift)),@q)>0
                order by day desc,line,shift
                """,
            ("payroll","rates")=>"""
                select p.employee,p.name,p.department,r.hourly,r.piece,r.effective,r.mode,coalesce(r.revision,0) revision
                 from hr_people p left join lateral (select * from hr_rates where employee=p.employee order by revision desc limit 1) r on true
                 where strpos(lower(concat_ws(' ',p.employee,p.name,p.department)),@q)>0 order by p.employee
                """,
            ("payroll","changes")=>"""
                select r.*,e.actor,e.at from hr_rates r join events e on e.id=r.operation
                  where strpos(lower(concat_ws(' ',employee,mode)),@q)>0 order by e.at desc,r.operation
                """,
            ("payroll","statements")=>"""
                select s.operation,s.begins,s.ends,s.revision,e.actor,e.at,s.note,
                 (select count(*) from hr_exports where statement=s.operation) exports,
                 (select sum((v->>'total')::numeric) from jsonb_array_elements(s.details) v) total
                 from hr_statements s join events e on e.id=s.operation order by e.at desc,s.operation
                """,
            _=>throw new Rule("未知人事视图")
        };
        var data=await db.Get("select coalesce(json_agg(x),'[]') as rows from ("+sql+" limit 31 offset @skip) x",args);
        var rows=data["rows"]!.AsArray();
        data["more"]=rows.Count>30;
        if(rows.Count>30)rows.RemoveAt(30);
        data["today"]=today.ToString("yyyy-MM-dd");
        if(menu=="hr")data["refs"]=await db.Get("""
          select array(select to_jsonb(u) from (select id,name,lines from access_units order by name) u) units,
           array(select to_jsonb(s) from (select distinct line,station from hr_stations order by line,station) s) stations,
           (select count(*) from hr_people where enabled) active,
           (select count(*) from hr_matrix where enabled and valid_to between production_date(now()) and production_date(now())+30) expiring,
           (select count(*) from hr_current where day between @lo and @hi and status='排班') awaiting
          """,args);
        return data;
    }
}
