namespace Hegu.MES.Application;

public static class LabDesign
{
    public static void Validate(Guid id,string factory,int revision,string note)
    {
        if(id==Guid.Empty || !LabProtocol.Text(factory,40) || revision<0 || !LabProtocol.Text(note,300) || note.Length<4)
            throw new Rule("请填写工厂、操作号、版本与 4 至 300 字说明");
    }

    public static LabProtocol Build(LabStandardRequest r)
    {
        if(r.Points is not {Length:>=1 and <=40})throw new Rule("请添加 1 至 40 个检验项目");
        var protocol=new LabProtocol(r.Basis,r.KeepDays,r.Points.Select(p=>{
            if(p==null || p.Blocking==null)throw new Rule("请明确每个项目是否为放行必检");
            return new LabPoint(p.Category,p.Name,p.Method,p.Unit,p.Low==""?null:LabProtocol.Number(p.Low),
                p.High==""?null:LabProtocol.Number(p.High),p.Expected,p.Day,p.Blocking.Value);
        }).ToArray());
        protocol.Validate();
        return protocol;
    }

    public static string Permission(LabSampleRequest r)
    {
        Validate(r.Id,r.Factory,r.Revision,r.Note);
        if(r.Retest && (r.Action!="登记" || string.IsNullOrWhiteSpace(r.Batch)))throw new Rule("到期复检必须选择待复检料体");
        if(!LabProtocol.Text(r.Code,60))throw new Rule("请填写样品编号");
        if(r.Action=="登记")
        {
            if(r.Publication==null || r.Revision!=0 || r.Line<=0 || !LabProtocol.Text(r.Lot,80) ||
                !LabProtocol.Text(r.Location,80) || !LabProtocol.Text(r.Unit,12) || LabProtocol.Number(r.Quantity)<=0)
                throw new Rule("请核对标准、产线、批号、留样位置及数量");
        }
        else if(r.Batch!="" || r.Publication!=null || r.Line!=0 || r.Lot!="" || r.Location!="" || r.Quantity!="" || r.Unit!="")
            throw new Rule("已登记的样品信息不可修改");
        if(r.Action is not ("检验" or "复测") && (r.Point!=0 || r.Value!="" || r.Evidence!=""))
            throw new Rule("请勿随审批提交测量数据");
        return r.Action switch {
            "登记" or "检验" or "复测"=>"labInspect",
            "复核"=>"labReview",
            "模拟放行" or "终审通过" or "拒绝"=>"labDecide",
            "处置"=>"labDispose",
            _=>throw new Rule("未知质检操作")
        };
    }
}
