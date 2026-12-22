namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Workforce(IOperationRequest? input)
    {
        Require(wo=="" && batch=="" && lot=="" && qty==0,"人事单据不接受关联批号或库存数量");
        static string Text(string? value,int max=60)
        {
            if(string.IsNullOrWhiteSpace(value)||value.Length>max||value.Any(char.IsControl)||value!=value.Trim())
                throw new Rule("请检查必填字段、长度及首尾空格");
            return value;
        }
        var reason=Text(p.Need("note"),200);
        if(input is not (PayRequest or PayExportRequest))Text(p["employee"]?.GetValue<string>(),32);
        if(input is not PayExportRequest)Require(p["revision"]!=null&&p.Num("revision") is >=0 and <10000000,"请刷新资料版本");
        if(input is RosterRequest or TimeRequest)Require(p.Need("shift") is "白班" or "夜班","请指定白班或夜班");
        switch(input)
        {
            case EmployeeRequest r:
                Text(r.Name);Text(r.Post);
                if(!string.IsNullOrEmpty(r.Login))Text(r.Login);
                Require(r.Joined.Year>=1900 && r.Enabled.HasValue && r.Unit!=Guid.Empty,"请确认入职日、部门及在职状态");
                break;
            case SkillRequest r:
                Text(r.Station);Text(r.Evidence,100);
                Require(r.Enabled.HasValue && r.ValidFrom.Year>=1900 && r.ValidTo>=r.ValidFrom &&
                    r.Grade is "学习" or "独立" or "带教","请确认技能等级及有效期");
                break;
            case RosterRequest r:
                Text(r.Team);Text(r.Station);
                Require(r.Day.Year>=1900 && r.Day.Year<9999,"请选择生产日");
                break;
            case TimeRequest r:
                Require(r.Revision>0 && r.Day.Year>=1900,"请选择排班记录");break;
            case RateRequest r:
                Require(r.Effective.Year>=1900,"请选择单价生效日");
                Wages.Validate(r.Mode,r.Hourly,r.Piece);break;
            case PayRequest r:
                Require(r.From.Year>=1900 && r.To>=r.From && r.To.DayNumber-r.From.DayNumber<31 &&
                    r.Token?.Length==64,"请选择不超过 31 个生产日的已试算期间");break;
            case PayExportRequest r: Text(r.Statement,100);break;
            default:throw new Rule("无效人事指令");
        }
        // Public event history contains neither payroll amounts nor personnel details.
        note="人事管理 · "+action;
        await Event();logged=true;
        response["revision"]=await store.Workforce.Record(input!,reason,id);
    }
}
