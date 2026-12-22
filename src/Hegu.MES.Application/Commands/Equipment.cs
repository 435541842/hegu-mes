namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Equipment(IOperationRequest? input)
    {
        Require(batch=="" && wo=="" && lot=="" && (input is SparePostRequest || qty==0),"请核对设备单据");
        string Field(string key,int size=80)
        {
            var v=p.Need(key);
            Require(v.Length<=size && !v.Any(char.IsControl) && p.Str(key)==p[key]!.ToString(),"请核对 "+key+"，去掉首尾空格或换行");
            return v;
        }
        var repo=store.Equipment;
        var key=Field(input is SpareRequest or SparePostRequest?"part":"machine",48);
        note=key+" · "+Field("note",200);
        await Event();logged=true;
        switch(input)
        {
            case MachineRequest m:
                Field("name");Field("model");Field("unit",12);Field("instructions",200);Maintenance.CheckMoney(m.LossRate);Maintenance.Tasks(m.Checklist);Field("owner");
                Require(m.Enabled.HasValue && m.Line>0 && m.InspectDays is >=1 and <=3650 &&
                    m.MaintainDays is >=1 and <=3650 && m.Protocol is "手工" or "PLC" or "Modbus TCP" or "OPC UA" or "电子秤 TCP",
                    "请核对产线、点检保养周期及采集方式");
                if(m.Protocol!="手工")Field("point",120);
                WarehousePolicy.DecimalValue(p.Need("ideal"),3,false);
                await repo.Save(m);break;
            case ServiceRequest s:
                Require(s.Kind is "点检" or "保养" && s.Result is "正常" or "异常","请核对作业及结果");
                var reported=s.Result=="异常"?Code("WX"):"";
                await repo.Service(s,reported,actor);
                if(reported!="")response["ticket"]=reported;
                break;
            case RepairRequest r:
                Maintenance.Job(action,r.Andon,r.AndonRevision,r.Priority,r.Minutes,r.Hourly,r.External);
                var ticket=action=="repairOpen"?Code("WX"):Field("ticket");
                if(action=="repairAssign")Field("assignee");
                if(action=="repairAccept")Require(r.Decision is "通过" or "返工","请选择验收结果");
                await repo.Repair(r,action,ticket,staff);
                response["ticket"]=ticket;break;
            case StopRequest s:
                var ending=action=="stopEnd";
                if(!ending)Require(s.Reason is "设备故障" or "换型清洗" or "缺料" or "保养" or "质量等待" or "其他","请选择停机原因");
                var stop=ending?Field("stop"):Code("TJ");
                await repo.Stop(s,stop,ending);
                response["stop"]=stop;break;
            case SpareRequest part:
                Maintenance.CheckMoney(part.UnitCost);
                Field("name");Field("unit",12);
                Require(part.Minimum is >=0 and <=10000000,"请设置备件安全库存");
                await repo.Part(part);break;
            case SparePostRequest post:
                Require(post.Kind is "入库" or "领用" or "退回" && Units>0,"请核对备件业务");
                Field("voucher");
                if(post.Kind!="入库")Field("ticket");
                else Require(string.IsNullOrEmpty(post.Ticket),"备件入库不得指定维修单");
                await repo.Post(post);break;
            case ShiftOutputRequest output:
                Require(output.Shift is "白班" or "夜班" && output.Source is "设备计数" or "产线报工" or "联网采集"
                    && output.Rejects is >=0 and <=10000000 && output.Total is >=0 and <=10000000,
                    "请核对班次、计数方式和产量");
                WarehousePolicy.DecimalValue(p.Need("ideal"),3,false);
                response["total"]=await repo.Output(output,PlanDay(output.Day,true));break;
            default:throw new Rule("无法识别设备操作");
        }
    }
}
