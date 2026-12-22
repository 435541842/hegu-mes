namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.Json.Nodes;

sealed class Equipment(Db db):IEquipment
{
    static DateTime Instant(string? raw)
    {
        if(!DateTime.TryParseExact(raw,"yyyy-MM-dd'T'HH:mm",System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,out var time) || time.Year is <2000 or >2099)
            throw new Rule("请输入有效的上海本地日期和时间");
        var utc=DateTime.SpecifyKind(time.AddHours(-8),DateTimeKind.Utc);
        if(utc>DateTime.UtcNow)throw new Rule("不允许登记未来的作业时间");
        return utc;
    }

    async Task<JsonObject> Lock(string machine,bool requireEnabled=true)
    {
        var row=await db.Get("select * from machines where code=@machine for update",new {machine});
        if(requireEnabled && !row.Flag("enabled"))throw new Rule("设备已停用",409);
        return row;
    }

    Task Log(IOperationRequest r,string machine,string? ticket=null,string? tasks=null) =>
        db.Exec("insert into machine_log(operation,machine,ticket,details) values(@id,@machine,nullif(@ticket,''),@details::jsonb || case when @tasks::text is null then '{}'::jsonb else jsonb_build_object('tasks',@tasks::text) end)",
            new {r.Id,machine,ticket=ticket??"",tasks,details=JsonSerializer.Serialize(r,r.GetType(),JsonSerializerOptions.Web)});

    public async Task Bind(BindRequest r)
    {
        var asset=await Lock(r.Machine,r.Enabled==true);
        if(asset.Str("protocol")!=r.Protocol || asset.Str("point")!=r.Point)throw new Rule("设备点位已变更，请刷新",409);
        var prev=await db.One("select * from io_current where machine=@machine",r);
        if((prev?.Int("revision")??0)!=r.Revision)throw new Rule("通道配置已更新",409);
        var digest=r.Enabled==true ? r.Digest?.ToLowerInvariant()??prev?.Str("digest") : null;
        if(r.Enabled==true && string.IsNullOrEmpty(digest))throw new Rule("首次启用或重新启用时请生成新密钥");
        if(digest!=null && digest!=prev?.Str("digest"))
        {
            await db.Exec("select pg_advisory_xact_lock(310000001)");
            if(await db.Exists("select 1 from io_bindings where digest=@digest",new{digest}))
                throw new Rule("请使用从未绑定过的新密钥",409);
        }
        await db.Exec("""
            insert into io_bindings(machine,revision,protocol,point,enabled,digest,timeout_seconds,low,high,operation,note)
            values(@machine,@revision+1,@protocol,@point,@enabled,@digest,@timeoutSeconds,@low,@high,@id,@note)
            """,new{r.Machine,r.Revision,r.Protocol,r.Point,r.Enabled,digest,r.TimeoutSeconds,r.Low,r.High,r.Id,r.Note});
    }

    public async Task Save(MachineRequest r)
    {
        if(r.Revision!=0)
        {
            var old=await Lock(r.Machine,false);
            if(r.Retired==null && r.Enabled==true &&
                await db.Exists("select 1 from eam_assets where machine=@machine and retired is not null",r))
                throw new Rule("退役设备须在新版档案中明确取消退役后才能启用",409);
            if((r.Enabled!=true || old.Str("point")!=(r.Point??"") || old.Str("protocol")!=r.Protocol) &&
                await db.Exists("select 1 from io_current where machine=@machine and enabled",r))
                throw new Rule("请先停用采集通道，再调整点位、协议或停用设备",409);
            if(r.Enabled==false && await db.Exists("""
                select 1 from repair_jobs where machine=@machine and status<>'已验收'
                union all select 1 from machine_stops where machine=@machine and ended is null
                """,r))throw new Rule("请先处理未结维修和停机记录",409);
        }
        if(await db.Exec(r.Revision==0?"""
            insert into machines(code,name,line,model,owner_name,unit,ideal,inspect_days,maintain_days,
              inspect_due,maintain_due,instructions,protocol,point,enabled)
            select @machine,@name,id,@model,@owner,@unit,@ideal,@inspectDays,@maintainDays,current_date,
              current_date,@instructions,@protocol,coalesce(@point,''),@enabled from lines where id=@line
            on conflict do nothing
            """:"""
            update machines set name=@name,model=@model,owner_name=@owner,ideal=@ideal,
              inspect_due=least(inspect_due,current_date+@inspectDays),maintain_due=least(maintain_due,current_date+@maintainDays),
              inspect_days=@inspectDays,maintain_days=@maintainDays,instructions=@instructions,
              protocol=@protocol,point=coalesce(@point,''),enabled=@enabled,revision=revision+1
            where code=@machine and line=@line and unit=@unit and revision=@revision
            """,r)!=1)throw new Rule("设备码已使用、版本过期或产线与单位不符",409);
        if(r.SerialNo?.Length>64 || r.SerialNo?.Any(char.IsControl)==true ||
           r.Retired==true && (r.Enabled!=false || r.Revision==0) ||
           r.Commissioned>DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8)) ||
           r.Commissioned?.Year<1900 || r.Warranty?.Year is <1900 or >2199)
            throw new Rule("请核对出厂编号、投用日期和退役状态，退役前须先建档并选择停用");
        if(!await db.Exists("""
            select 1 from (select 1) seed left join eam_assets x on x.machine=@machine
            where (@retired::boolean is false or x.retired is null or x.retired>=coalesce(@commissioned::date,x.commissioned,'-infinity'::date))
              and coalesce(@warranty::date,x.warranty,'infinity'::date) >= coalesce(@commissioned::date,x.commissioned,'-infinity'::date)
            """,r))throw new Rule("保修截止或退役日期不能早于投用日期");
        await db.Exec("""
                insert into eam_assets(machine,loss_rate,checklist,serial_no,commissioned,warranty,retired)
                values(@machine,@lossRate,coalesce(@checklist,''),@serialNo,@commissioned,@warranty,case when @retired::boolean then current_date end)
                on conflict(machine) do update set loss_rate=coalesce(@lossRate,eam_assets.loss_rate),
                   checklist=coalesce(@checklist,eam_assets.checklist),serial_no=coalesce(@serialNo,eam_assets.serial_no),
                   commissioned=coalesce(@commissioned,eam_assets.commissioned),warranty=coalesce(@warranty,eam_assets.warranty),
                   retired=case when @retired::boolean then coalesce(eam_assets.retired,current_date)
                     when @retired is false then null else eam_assets.retired end
                """,r);
        await Log(r,r.Machine);
    }

    async Task Open(string ticket,string machine,string description,string reporter,string source,string priority="普通",long? andon=null)
    {
        await db.Exec("""
            insert into repair_jobs(ticket,machine,description,reporter,status)
            values(@ticket,@machine,@description,@reporter,'待派工')
            """,new {ticket,machine,description,reporter});
        await db.Exec("""
            insert into eam_jobs(ticket,source,priority,andon,loss_rate)
            values(@ticket,@source,@priority,@andon,(select loss_rate from eam_assets where machine=@machine))
            """,new {ticket,machine,source,priority,andon});
    }

    public async Task Service(ServiceRequest r,string ticket,string actor)
    {
        var asset=await Lock(r.Machine);
        if(asset.Int("revision")!=r.Revision)throw new Rule("计划已变更，请刷新",409);
        var checklist=await db.Scalar("select checklist from eam_assets where machine=@machine",r);
        Maintenance.Verify(checklist,r.Findings,r.Result);
        if(await db.Exists("""
            select 1 from repair_jobs j join eam_jobs x using(ticket)
            where j.machine=@machine and j.status<>'已验收' and x.source=@kind
            """,r))throw new Rule("上次同类异常尚未验收，请先处理原维修单",409);
        if(ticket!="")await Open(ticket,r.Machine,r.Kind+"异常 · "+r.Note,actor,r.Kind);
        await db.Exec("""
            update machines set
              inspect_due=case when @kind='点检' and @result='正常' then current_date+inspect_days else inspect_due end,
              maintain_due=case when @kind='保养' and @result='正常' then current_date+maintain_days else maintain_due end,
              revision=revision+1 where code=@machine
            """,r);
        await Log(r,r.Machine,ticket,checklist);
    }

    public async Task Repair(RepairRequest r,string action,string ticket,Staff staff)
    {
        var asset=await Lock(r.Machine);
        if(action=="repairOpen")
        {
            if(r.Andon!=null)
            {
                if(staff.Role=="custom")
                    (await ScopedAccess.Load(db,staff)).Authorize("andonHandle",DateTimeOffset.UtcNow);
                else if(!AndonRole.For(staff.Role).Handle)throw AccessProfile.Denied();
                var call=await db.One("""
                    select revision from andon_calls where id=@andon and line=@line and owner=@login
                      and kind='设备' and state='处理中' for update
                    """,new {r.Andon,line=asset.Int("line"),staff.Login});
                if(call==null)throw new Rule("须由该产线设备安灯的当前接单人转报修",403);
                if(call.Int("revision")!=r.AndonRevision || await db.Exists("select 1 from eam_jobs where andon=@andon",r))
                    throw new Rule("呼叫已变更或已转报修，请刷新",409);
            }
            await Open(ticket,r.Machine,r.Note,staff.Login,r.Andon==null?"报修":"安灯",r.Priority??"普通",r.Andon);
            if(r.Stopped)
                await InsertStop(r.Machine,"TJ-"+ticket,r.Id,"设备故障",DateTime.UtcNow,null,ticket);
        }
        else
        {
            var row=await db.Get("select * from repair_jobs where ticket=@ticket and machine=@machine for update",r);
            var job=new RepairJob(row.Str("status"),row.Str("assignee"),row.Str("finisher"),row.Int("revision"));
            var status=job.Transition(action,staff.Login,r.Revision,r.Decision??"");
            var person=job.Assignee;
            if(action=="repairAssign")
            {
                person=r.Assignee!.ToLowerInvariant();
                if(!(staff.IsDemo && person is "admin" or "leader") && !await db.Exists("""
                    select 1 from users u where u.login=@person and u.enabled and (u.role_key in ('admin','leader')
                    or exists(select 1 from current_access a,jsonb_array_elements(a.roles) as rights(entry)
                      where a.login=u.login and @line=any(a.lines) and (rights.entry->'actions') ? 'repairFinish'
                      and (rights.entry->'menus') ? 'equipment'))
                    """,new {person,line=asset.Int("line")}))throw new Rule("请指定有该产线维修完工权限的有效登录账号");
            }
            if(action=="repairFinish" && r.Minutes!=null)
                await db.Exec("""
                    insert into eam_effort(operation,ticket,minutes,hourly,external_fee)
                    values(@id,@ticket,@minutes,@hourly,@external)
                    """,r);
            if(action=="repairFinish")
                await db.Exec("update machine_stops set ended=clock_timestamp(),closed=@id where ticket=@ticket and ended is null",r);
            await db.Exec("""
                update repair_jobs set status=@status,assignee=@person,
                  finisher=case when @status='待验收' then @actor when @status='维修中' then null else finisher end,
                  reviewer=case when @status='已验收' then @actor end,
                  revision=revision+1,updated=clock_timestamp() where ticket=@ticket
                """,new {ticket,person,actor=staff.Login,status});
        }
        await Log(r,r.Machine,ticket);
    }

    async Task InsertStop(string machine,string code,string id,string reason,DateTime started,DateTime? ended,string ticket)
    {
        if(ended<=started)throw new Rule("复机时间须晚于停机时间");
        if(await db.Exec("""
            insert into machine_stops(code,machine,reason,started,ended,ticket,opened,closed)
            select @code,@machine,@reason,@started,@ended,nullif(@ticket,''),@id,
              case when @ended::timestamptz is not null then @id end
            where not exists(select 1 from machine_stops where machine=@machine
              and tstzrange(started,ended,'[)') && tstzrange(@started,@ended,'[)'))
            """,new {machine,code,reason,started,ended,ticket,id})!=1)
            throw new Rule("同一设备停机时段重叠，请先核对已有记录",409);
    }

    public async Task Stop(StopRequest r,string code,bool ending)
    {
        await Lock(r.Machine);
        if(!ending)
            await InsertStop(r.Machine,code,r.Id,r.Reason!,string.IsNullOrEmpty(r.Started)?DateTime.UtcNow:Instant(r.Started),
                string.IsNullOrEmpty(r.Ended)?null:Instant(r.Ended),"");
        else
        {
            var ended=string.IsNullOrEmpty(r.Ended)?DateTime.UtcNow:Instant(r.Ended);
            if(await db.Exec("""
                update machine_stops set ended=@ended,closed=@id where machine=@machine and code=@code
                and started<@ended and ended is null
                """,new {r.Machine,code,ended,r.Id})!=1)throw new Rule("停机记录已关闭或复机时间不符",409);
        }
        await Log(r,r.Machine);
    }

    public async Task Part(SpareRequest r)
    {
        if(await db.Exec(r.Revision==0?"""
            insert into spare_parts(code,name,unit,minimum) values(@part,@name,@unit,@minimum) on conflict do nothing
            """:"""
            update spare_parts set name=@name,minimum=@minimum,revision=revision+1
            where code=@part and revision=@revision and unit=@unit
            """,r)!=1)throw new Rule("备件已存在或版本、计量单位不符",409);
        if(r.UnitCost!=null)await db.Exec("""
            insert into eam_prices(part,unit_cost) values(@part,@unitCost)
            on conflict(part) do update set unit_cost=excluded.unit_cost
            """,r);
    }

    public async Task Post(SparePostRequest r)
    {
        if(r.Kind!="入库")
        {
            var job=await db.Get("select status from repair_jobs where ticket=@ticket for update",r);
            if(job.Str("status")!="维修中")throw new Rule("请在维修中领用或退回备件",409);
            if(r.Kind=="退回" && !await db.Exists("""
                select 1 from spare_ledger where ticket=@ticket and part=@part
                having sum(case when kind='领用' then amount else -amount end)>=@qty
                """,r))throw new Rule("退回超出该维修单净领用数量",409);
        }
        await db.Get("select code from spare_parts where code=@part for update",r);
        if(r.Kind=="领用")await db.Exec("""
            insert into eam_used(ticket,part,unit_cost)
            select @ticket,@part,(select unit_cost from eam_prices where part=@part)
            where not exists(select 1 from spare_ledger where ticket=@ticket and part=@part)
            on conflict do nothing
            """,r);
        if(await db.Exec("""
            with adjusted as (
              update spare_parts set balance=balance+case when @kind='领用' then -@qty else @qty end
              where code=@part and (@kind<>'领用' or balance>=@qty) returning balance
            )
            insert into spare_ledger(operation,part,ticket,kind,amount,balance,voucher)
            select @id,@part,nullif(@ticket,''),@kind,@qty,balance,@voucher from adjusted on conflict do nothing
            """,r)!=1)throw new Rule("备件库存不足或凭证已登记",409);
    }

    public async Task<int> Output(ShiftOutputRequest r,DateOnly day)
    {
        var asset=await Lock(r.Machine);
        var starts=Instant(r.Starts);var ends=Instant(r.Ends);
        var args=new {r.Id,r.Machine,day,r.Shift,starts,ends,r.Ideal,r.Source,r.Total,r.Rejects,r.Revision,
            line=asset.Int("line")};
        if(ends<=starts || !await db.Exists("""
            select 1 where @starts>=shift_at(@day,@shift='夜班')
             and @ends<=case when @shift='夜班' then shift_at(@day+1,false) else shift_at(@day,true) end
            """,args))throw new Rule("计划时间段须在所选生产日的班次内，且起止时间有效");
        if(r.Source=="产线报工" && (asset.Str("unit")!="箱" || !await db.Exists("""
            select 1 where @total=equipment_output(@line,@starts,@ends)
            """,args)))throw new Rule("仅按箱计数可引用报工，数量已变化请重新读取",409);
        JsonObject? evidence=null;
        if(r.Source=="联网采集")
        {
            evidence=await db.Get("""
                select io_window(@machine,@starts,@ends) as raw where @starts=shift_at(@day,@shift='夜班')
                and @ends=case when @shift='夜班' then shift_at(@day+1,false) else shift_at(@day,true) end
                """,args);
            var x=evidence["raw"]!.AsObject();
            if(x["issue"]!=null || x.Num("total")!=r.Total || x.Num("rejects")!=r.Rejects)
                throw new Rule("请复核采集完整性和班次计数，刷新后重试",409);
        }
        _=Effectiveness.Calculate((decimal)(ends-starts).TotalSeconds,0,r.Ideal,r.Total!.Value,r.Rejects!.Value);
        if(await db.Exec("""
            insert into machine_shifts(operation,machine,day,shift,starts,ends,ideal,source,total,rejects,revision)
            select @id,@machine,@day,@shift,@starts,@ends,@ideal,@source,@total,@rejects,@revision+1
            where @revision=(select coalesce(max(revision),0) from machine_shifts
              where machine=@machine and day=@day and shift=@shift) on conflict do nothing
            """,args)!=1)throw new Rule("该班数据已变更，请从原记录修订",409);
        if(evidence!=null)await db.Exec("insert into io_evidence values(@id,@raw::jsonb)",new{r.Id,raw=evidence["raw"]!.ToJsonString()});
        return r.Total.Value;
    }
}
