namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Scheduling(IOperationRequest? input)
    {
        Require(wo=="" && batch=="" && lot=="" && qty==0,"排程操作不能附带现场业务单据");
        var reason=p.Need("note");
        Require(reason.Length<=200 && !reason.Any(char.IsControl),"操作原因限 200 字");
        switch(input)
        {
            case LaneRequest r:
                Require(r.Enabled.HasValue && r.Calendar!=null && r.Calendar.All(c=>c!=null),"请确认启用状态与出勤计划");
                var config=new ScheduleLine(r.Line,r.Revision,r.Enabled!.Value,r.Products,r.Machine,
                    r.Start,r.End,r.Speed,r.People,r.Required,r.Setup,r.Clean,r.Calendar!.Select(c=>new ShiftCrew(c.Day,c.People)).ToArray(),r.UseRoster,r.RequiredStations??[]);
                config.Validate();
                note=$"产线 {r.Line} · 资源版本 {r.Revision+1} · {reason}";
                await Event();logged=true;
                await store.Scheduling.Configure(config,id);
                response["revision"]=r.Revision+1;
                break;
            case PublishRequest r:
                Require(r.Days is >=1 and <=14 && r.Token?.Length==64 && r.Urgent is {Length:<=100}
                    && FiniteSchedule.Strategies.Contains(r.Strategy),"请重新模拟后选择排程方案");
                note=$"{r.Strategy} · {r.Days} 天 · {reason}";
                await Event();logged=true;
                var result=await store.Scheduling.Publish(r);
                response["revision"]=result.Revision;
                response["count"]=result.Count;
                break;
            default:throw new Rule("调度操作无效");
        }
    }
}
