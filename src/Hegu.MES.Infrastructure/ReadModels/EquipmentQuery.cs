namespace Hegu.MES.Infrastructure;

using Npgsql;
using System.Text.Json.Nodes;
using System.Text.Json;

static class EquipmentQuery
{
    public static async Task<JsonObject> Read(NpgsqlDataSource source,Staff staff,string menu,string section,string query,
        int page,string day,string shift,string machine,int line,int days,string due,CancellationToken ct)
    {
        if(due is not ("" or "late" or "today" or "week" or "month") || line<0 || days is not (7 or 30 or 90 or 365) || query.Length>100 || page is <0 or >1000000)throw new Rule("请检查查询条件");
        await using var conn=await source.OpenConnectionAsync(ct);
        await using var tx=await conn.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var db=new Db(conn, ct);
        bool telemetry=true;
        int[] scope=[];
        if(staff.Role=="custom")
        {
            var profile=await ScopedAccess.Load(db,staff);
            if(!profile.Roles.Any(r=>r.Menus.Contains(menu)))throw AccessProfile.Denied();
            telemetry=profile.Roles.Any(r=>r.Menus.Contains("telemetry"));
            scope=profile.Lines;
        }
        else if(staff.Role is not ("admin" or "viewer" or "leader") &&
             !(staff.Role=="warehouse" && menu=="spares") &&
             !(staff.Role=="operator" && menu is "equipment" or "oee"))throw AccessProfile.Denied();
        DateOnly? chosen=null;
        if(day!="")
        {
            if(!DateOnly.TryParseExact(day,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,out var value) || value.Year is <2000 or >2099)throw new Rule("生产日无效");
            chosen=value;
        }
        if(line!=0 && staff.Role=="custom" && !scope.Contains(line))throw AccessProfile.Denied();
        var args=new {line,days,due,telemetry,allLines=staff.Role!="custom",scope,q=query.Trim().ToLowerInvariant(),skip=page*40,day=chosen,night=shift=="夜班",machine};
        if(menu=="oee" && section=="preview")
        {
            if(chosen==null || shift is not ("白班" or "夜班"))throw new Rule("请选择班次");
            return await db.Get("""
                with bounds as (select shift_at(@day,@night) lo,
                  case when @night then shift_at(@day+1,false) else shift_at(@day,true) end hi)
                select to_char(lo,'YYYY-MM-DD"T"HH24:MI') starts,to_char(hi,'YYYY-MM-DD"T"HH24:MI') ends,
                  equipment_output(line,lo,hi) total,hi<=now() complete,
                  case when @telemetry then io_window(code,lo,hi) end as signal
                from machines,bounds where code=@machine and (@allLines or line=any(@scope))
                """,args);
        }
        var sql=(menu,section) switch
        {
            ("equipment","assets" or "plans")=>"""
                select m.*,l.name line_name,x.loss_rate,x.checklist,x.serial_no,x.commissioned,x.warranty,x.retired,
                 least(m.inspect_due,m.maintain_due)-current_date remaining,
                 (select count(*) from repair_jobs where machine=m.code and status<>'已验收') jobs,
                 (select code from machine_stops where machine=m.code and ended is null) stopped
                from machines m join lines l on l.id=m.line left join eam_assets x on x.machine=m.code where (@line=0 or m.line=@line) and (@allLines or m.line=any(@scope))
                and strpos(lower(concat_ws(' ',m.code,m.name,m.model,m.owner_name,l.name,x.serial_no)),@q)>0
                """+(section=="plans"?"""
                 and m.enabled and case @due
                   when 'late' then least(m.inspect_due,m.maintain_due)<current_date
                   when 'today' then least(m.inspect_due,m.maintain_due)<=current_date
                   when 'week' then least(m.inspect_due,m.maintain_due)<=current_date+7
                   when 'month' then least(m.inspect_due,m.maintain_due)<=current_date+30
                   else true end
                 order by least(m.inspect_due,m.maintain_due),m.code
                """:" order by m.line,m.code"),
            ("equipment","repairs")=>"""
                select j.*,m.name,m.line,x.priority,x.andon,x.source,
                 (select e.note from machine_log a join events e on e.id=a.operation where a.ticket=j.ticket order by a.created desc limit 1) last_note,
                 (select json_agg(x) from (select part,sum(case when kind='领用' then amount else -amount end) net
                    from spare_ledger where ticket=j.ticket group by part order by part) x) parts
                from repair_jobs j join machines m on j.machine=m.code left join eam_jobs x using(ticket) where (@line=0 or m.line=@line) and (@allLines or m.line=any(@scope))
                and strpos(lower(concat_ws(' ',j.ticket,j.machine,m.name,j.assignee,j.description)),@q)>0
                order by (j.status='已验收'),coalesce(x.priority='紧急',false) desc,j.updated desc,j.ticket
                """,
            ("equipment","costs")=>"""
                select c.*,m.name,m.line from eam_costs c join machines m on m.code=c.machine
                where (@allLines or m.line=any(@scope)) and (@line=0 or m.line=@line)
                and strpos(lower(concat_ws(' ',c.ticket,c.machine,m.name)),@q)>0
                order by c.updated desc,c.ticket
                """,
            ("equipment","reliability")=>"""
                select m.code,m.name,m.line,l.name line_name,m.enabled,r.*,
                  (select count(*) from repair_jobs j where j.machine=m.code) lifetime_jobs,
                  (select count(*) from machine_log a join events e on e.id=a.operation
                     where a.machine=m.code and e.action='serviceLog') lifetime_services
                from (select * from machines where (@allLines or line=any(@scope)) and (@line=0 or line=@line)
                  and strpos(lower(concat_ws(' ',code,name,model)),@q)>0 order by line,code
                  limit 41 offset @skip) m join lines l on l.id=m.line
                cross join lateral eam_reliability(m.code,now()-make_interval(days=>@days),now()) r
                order by m.line,m.code
                """,
            ("equipment","stops")=>"""
                select s.*,m.name,m.line,e.actor,e.note,round(extract(epoch from coalesce(s.ended,now())-s.started)/60,2) minutes
                from machine_stops s join machines m on s.machine=m.code join events e on e.id=s.opened
                where (@line=0 or m.line=@line) and (@allLines or m.line=any(@scope)) and strpos(lower(concat_ws(' ',s.code,s.machine,m.name,s.reason,s.ticket)),@q)>0
                order by s.ended is not null,s.started desc,s.code
                """,
            ("equipment","history")=>"""
                select a.*,m.name,m.line,e.actor,e.action,e.note from machine_log a join machines m on m.code=a.machine
                join events e on a.operation=e.id where (@line=0 or m.line=@line) and (@allLines or m.line=any(@scope))
                and strpos(lower(concat_ws(' ',a.machine,m.name,a.ticket,e.actor,e.note)),@q)>0 order by a.created desc,a.operation
                """,
            ("spares","parts")=>"""
                select p.*,x.unit_cost from spare_parts p left join eam_prices x on x.part=p.code where strpos(lower(concat_ws(' ',code,name)),@q)>0
                order by (balance<=minimum) desc,code
                """,
            ("spares","ledger")=>"""
                select s.*,p.name,p.unit,j.machine,e.actor,e.note from spare_ledger s join spare_parts p on p.code=s.part
                left join repair_jobs j on j.ticket=s.ticket join events e on e.id=s.operation
                where strpos(lower(concat_ws(' ',s.part,p.name,s.ticket,s.voucher,j.machine)),@q)>0
                order by s.created desc,s.operation
                """,
            ("oee","entry")=>"""
                select m.code,m.name,m.line,m.unit,m.ideal from machines m where m.enabled and (@allLines or m.line=any(@scope))
                and strpos(lower(concat_ws(' ',m.code,m.name)),@q)>0 order by m.line,m.code
                """,
            ("oee","metrics")=>"""
                select * from machine_metrics where (@allLines or line=any(@scope)) and (@day::date is null or day=@day)
                and strpos(lower(concat_ws(' ',machine,name)),@q)>0 order by day desc,starts desc,machine
                """,
            ("oee","versions")=>"""
                select s.*,m.name,m.unit,e.actor,e.note,case when @telemetry then (select evidence from io_evidence where operation=s.operation) end as evidence from machine_shifts s join machines m on m.code=s.machine
                join events e on e.id=s.operation where (@allLines or line=any(@scope)) and (@day::date is null or day=@day)
                and strpos(lower(concat_ws(' ',s.machine,m.name)),@q)>0 order by e.at desc,s.operation
                """,
            ("oee","loss")=>"""
                select reason,sum((v->>'seconds')::numeric) seconds,count(*) spans from machine_metrics m
                cross join lateral json_array_elements(m.reasons) v
                cross join lateral (select v->>'reason' reason) reason_name
                where (@allLines or line=any(@scope)) and (@day::date is null or day=@day)
                and strpos(lower(concat_ws(' ',machine,name)),@q)>0 group by reason order by seconds desc,reason
                """,
            _=>throw new Rule("未知设备查询")
        };
        var paging=menu=="equipment" && section=="reliability" ? "" : "limit 41 offset @skip";
        var result=await db.Get($"""
            select current_date today,production_date(now())-1 previous,
              coalesce((select json_agg(x) from ({sql} {paging}) x),'[]') rows
            """,args);
        if(menu=="equipment")
        {
            var totals=await db.Get("""
                select count(*) filter(where enabled) active,
                count(*) filter(where enabled and least(inspect_due,maintain_due)<=current_date) due,
                count(*) filter(where exists(select 1 from machine_stops s where s.machine=m.code and s.ended is null)) stopped,
                (select count(*) from repair_jobs j join machines a on a.code=j.machine where status<>'已验收' and (@line=0 or a.line=@line) and (@allLines or a.line=any(@scope))) pending,
                (select json_agg(l order by id) from (select id,name from lines where @allLines or id=any(@scope)) l) lines
                from machines m where (@line=0 or m.line=@line) and (@allLines or m.line=any(@scope))
                """,args);
            foreach(var pair in totals)result[pair.Key]=pair.Value?.DeepClone();
        }
        var rows=result["rows"]!.AsArray();
        result["more"]=rows.Count>40;
        if(rows.Count>40)rows.RemoveAt(40);
        if(menu=="oee" && section=="metrics")
            foreach(var value in rows)
            {
                var x=value!.AsObject();
                var rates=Effectiveness.Calculate(x.Num("planned"),x.Num("lost"),x.Num("ideal"),(int)x.Num("total"),(int)x.Num("rejects"));
                x["rates"]=JsonSerializer.SerializeToNode(rates,JsonSerializerOptions.Web);
            }
        return result;
    }
}
