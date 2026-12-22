namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

sealed class Workforce(Db db):IWorkforce
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    static DateTime? Stamp(string? value)
    {
        if(string.IsNullOrEmpty(value))return null;
        if(!DateTime.TryParseExact(value,"yyyy-MM-ddTHH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
            throw new Rule("请填写厂内日期和时间，精确到分钟");
        return date;
    }
    static void Changed(int rows)
    {
        if(rows!=1)throw new Rule("档案或排班已更新，请刷新后再操作",409);
    }
    public async Task<int> Record(IOperationRequest input,string reason,string operation)
    {
        // Roster mutations serialize with APS publication. No production stock is locked.
        await db.Exec("select pg_advisory_xact_lock(280000001)");
        switch(input)
        {
            case EmployeeRequest r:
            {
                var args=new {r.Employee,r.Name,r.Unit,r.Post,r.Joined,r.Revision,r.Enabled,login=r.Login??"",operation,reason};
                if(!await db.Exists("""
                  select 1 from access_units where id=@unit and (@login='' or
                   (exists(select from users where login=@login and enabled) and
                   not exists(select from hr_people where login=@login and employee<>@employee and enabled)))
                  """,args))
                    throw new Rule("部门不存在，或关联账号无效或已被其他在职员工绑定");
                Changed(await db.Exec("""
                  insert into hr_employees(employee,revision,name,unit,post,joined,login,enabled,operation,note)
                  select @employee,@revision+1,@name,@unit,@post,@joined,nullif(@login,''),@enabled,@operation,@reason
                   where coalesce((select revision from hr_people where employee=@employee),0)=@revision
                  """,args));
                return r.Revision+1;
            }
            case SkillRequest r:
            {
                var args=new {r.Employee,r.Line,r.Station,r.Grade,r.ValidFrom,r.ValidTo,r.Enabled,r.Evidence,r.Revision,operation,reason};
                if(!await db.Exists("""
                   select 1 from hr_people p join access_units u on u.id=p.unit
                   where p.employee=@employee and (not @enabled or (p.enabled and @line=any(u.lines)
                    and exists(select from hr_stations where line=@line and station=@station)))
                   """,args))throw new Rule("请核对员工、部门产线范围和实际工位");
                Changed(await db.Exec("""
                  insert into hr_skills(employee,line,station,revision,grade,valid_from,valid_to,evidence,enabled,operation,note)
                  select @employee,@line,@station,@revision+1,@grade,@validFrom,@validTo,@evidence,@enabled,@operation,@reason
                  where @revision=coalesce((select revision from hr_matrix where employee=@employee and line=@line and station=@station),0)
                  """,args));
                return r.Revision+1;
            }
            case RosterRequest r:
            {
                var args=new {r.Employee,r.Day,r.Shift,r.Line,r.Station,r.Team,r.Revision,operation,reason};
                await Open(r.Day);
                var old=await db.One("select * from hr_current where employee=@employee and day=@day and shift=@shift",args);
                if((old?.Int("revision")??0)!=r.Revision)throw new Rule("该员工同一班次已有排班或记录已变更",409);
                if(old!=null && old.Str("status") is not ("排班" or "撤班"))throw new Rule("请先复核已登记的考勤");
                if(r.Cancel)
                {
                    Changed(await db.Exec("""
                       insert into hr_shifts(employee,day,shift,revision,line,station,team,name,department,skill,starts,ends,status,operation,note)
                       select employee,day,shift,revision+1,line,station,team,name,department,skill,starts,ends,'撤班',@operation,@reason
                        from hr_current where employee=@employee and day=@day and shift=@shift and status='排班'
                       """,args));
                    return r.Revision+1;
                }
                if(await db.Exists("""
                   select 1 from hr_current where day=@day and shift=@shift and line=@line and employee<>@employee
                    and status<>'撤班' and (team<>@team or starts<>shift_at(@day,@shift='夜班')
                    or ends<>shift_at(@day+(@shift='夜班')::int,@shift='白班'))
                   """,args))throw new Rule("同线同班只能安排一个班组，请核对班组及班次边界");
                if(await db.Exec("""
                    insert into hr_shifts(employee,day,shift,revision,line,station,team,name,department,skill,starts,ends,status,operation,note)
                    select p.employee,@day,@shift,@revision+1,@line,@station,@team,p.name,p.department,m.revision,
                      shift_at(@day,@shift='夜班'),shift_at(@day+(@shift='夜班')::int,@shift='白班'),'排班',@operation,@reason
                    from hr_people p join hr_matrix m using(employee) join access_units u on u.id=p.unit
                    where p.employee=@employee and p.enabled and p.joined<=@day and @line=any(u.lines)
                      and m.line=@line and m.station=@station and m.enabled and m.grade in ('独立','带教')
                      and @day between m.valid_from and m.valid_to
                      and exists(select from hr_stations where line=@line and station=@station)
                    """,args)!=1)throw new Rule("员工未在职、工位无效或不具备当日独立上岗资格");
                return r.Revision+1;
            }
            case TimeRequest r:
            {
                await Open(r.Day);
                var row=await db.Get("""
                  select r.*,to_char(starts,'YYYY-MM-DD"T"HH24:MI') lo,to_char(ends,'YYYY-MM-DD"T"HH24:MI') hi,
                    to_char(clock_timestamp(),'YYYY-MM-DD"T"HH24:MI') clock
                  from hr_roster r where employee=@employee and day=@day and shift=@shift
                    and revision=@revision and status<>'撤班'
                  """,new {r.Employee,r.Day,r.Shift,r.Revision});
                if(r.Status=="出勤" && !row.Flag("qualified") && row.Str("status")!="出勤")
                    throw new Rule("上岗资格、部门或班次已变化，请复核");
                var time=new Attendance(Stamp(r.Arrival),Stamp(r.Departure),r.BreakMinutes);
                var minutes=time.Minutes(r.Status,Stamp(row.Str("lo"))!.Value,Stamp(row.Str("hi"))!.Value,Stamp(row.Str("clock"))!.Value);
                Changed(await db.Exec("""
                  insert into hr_shifts(employee,day,shift,revision,line,station,team,name,department,skill,starts,ends,status,
                    arrival,departure,rest,minutes,operation,note)
                  select employee,day,shift,revision+1,line,station,team,name,department,skill,starts,ends,@status,
                   @arrival::timestamp at time zone 'Asia/Shanghai',@departure::timestamp at time zone 'Asia/Shanghai',
                   @breakMinutes,@minutes,@operation,@reason from hr_current
                  where employee=@employee and day=@day and shift=@shift and revision=@revision
                  """,new {r.Employee,r.Day,r.Shift,r.Revision,r.Status,time.Arrival,time.Departure,r.BreakMinutes,minutes,operation,reason}));
                return r.Revision+1;
            }
            case RateRequest r:
                if(!await db.Exists("select 1 from hr_people where employee=@employee and joined<=@effective",new {r.Employee,r.Effective}))
                    throw new Rule("员工未登记或单价早于入职日");
                Changed(await db.Exec("""
                  insert into hr_rates(employee,revision,effective,mode,hourly,piece,operation,note)
                  select @employee,@revision+1,@effective,@mode,@hourly,@piece,@operation,@reason
                  where @revision=coalesce((select max(revision) from hr_rates where employee=@employee),0)
                  """,new {r.Employee,r.Revision,r.Effective,r.Mode,r.Hourly,r.Piece,operation,reason}));
                return r.Revision+1;
            case PayRequest r:
            {
                if(await db.Exists("select 1 where @last>=production_date(now())",new {last=r.To}))
                    throw new Rule("请在生产日结束后确认工资，避免锁定未完成的班次");
                var pay=await Preview(r.From,r.To);
                if(pay.Token!=r.Token||pay.Revision!=r.Revision)throw new Rule("出勤、报工或单价已变化，请重新试算",409);
                if(pay.Unmatched.Length>0)throw new Rule("存在无对应出勤班组的报工，请补齐排班和考勤");
                if(pay.Rows.Length==0||pay.Rows.Any(x=>x.Issue!=null))throw new Rule("不能确认空工资单或存在待复核项的期间");
                if(await db.Exists("""
                    select 1 from hr_statements where begins<=@hi and ends>=@lo
                      and (begins<>@lo or ends<>@hi or signature=@token)
                    """,new {lo=r.From,hi=r.To,r.Token}))throw new Rule("期间重叠或本版已确认，请核对原工资单",409);
                await db.Exec("""
                    insert into hr_statements(begins,ends,revision,operation,signature,details,note)
                    values(@lo,@hi,@revision+1,@operation,@token,@details::jsonb,@reason)
                    """,new {lo=r.From,hi=r.To,r.Revision,r.Token,operation,reason,details=JsonSerializer.Serialize(pay.Rows,Wire)});
                return r.Revision+1;
            }
            case PayExportRequest r:
                Changed(await db.Exec("""
                  insert into hr_exports(operation,statement,note)
                  select @operation,operation,@reason from hr_statements where operation=@statement
                  """,new {operation,r.Statement,reason}));
                return 1;
            default:throw new Rule("未知人事操作");
        }
    }
    async Task Open(DateOnly day)
    {
        if(await db.Exists("select 1 from hr_statements where @day between begins and ends",new {day}))
            throw new Rule("生产日已确认工资，不能直接改排班或考勤",409);
    }
    public sealed record Calculation(Wage[] Rows,string Token,int Revision,string[] Unmatched)
    {
        public decimal Total=>Rows.Sum(x=>x.Total);
    }
    public async Task<Calculation> Preview(DateOnly lo,DateOnly hi)
    {
        var raw=await db.Scalar("""
            select coalesce(jsonb_agg(to_jsonb(x) order by day,shift,line,employee),'[]')::text from (
              select r.employee,r.name,r.department,r.day,r.shift,r.line,r.team,r.station,r.status,r.minutes,r.revision,
                p.mode,p.hourly,p.piece,p.revision "rateVersion",k.boxes,k.pending,k.ended
              from hr_current r join hr_results(@lo,@hi) k using(day,shift,line,team)
              left join lateral (select * from hr_rates where employee=r.employee and effective<=r.day
                order by effective desc,revision desc limit 1) p on true
              where r.day between @lo and @hi and r.status<>'撤班' limit 10001
            ) x
            """,new {lo,hi});
        var inputs=JsonSerializer.Deserialize<PayInput[]>(raw,Wire)!;
        if(inputs.Length>10000)throw new Rule("核算明细超过一万行，请缩短期间");
        var gaps=await db.Scalar("""
            select coalesce(json_agg(g.label order by g.label),'[]')::text from (
              select distinct concat(production_date(r.occurred_at),' · ',o.line,' 号线 · ',
               case when r.occurred_at<shift_at(production_date(r.occurred_at),true) then '白班' else '夜班' end) label
              from reports r join batches b on b.code=r.batch join orders o on o.code=b.wo
              where not r.voided and r.occurred_at>=shift_at(@lo,false) and r.occurred_at<shift_at(@hi+1,false)
               and not exists(select 1 from hr_current h where h.line=o.line and h.day between @lo and @hi
                and h.status in ('排班','出勤') and h.starts<=r.occurred_at and h.ends>r.occurred_at)
            ) g
            """,new {lo,hi});
        var token=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lo.ToString("O")+hi.ToString("O")+raw+gaps)));
        var revision=int.Parse(await db.Scalar("select coalesce(max(revision),0) from hr_statements where begins=@lo and ends=@hi",new {lo,hi}));
        return new(Wages.Calculate(inputs),token,revision,JsonSerializer.Deserialize<string[]>(gaps)!);
    }
}
