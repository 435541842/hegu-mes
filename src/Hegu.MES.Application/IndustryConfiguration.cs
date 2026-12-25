namespace Hegu.MES.Application;

public static class IndustryConfiguration
{
    public static IndustrySelection? Validate(IndustryRequest request)
    {
        if(request.Id==Guid.Empty || request.Revision<0 || string.IsNullOrWhiteSpace(request.Factory) ||
           request.Note?.Trim().Length is not (>=4 and <=300) || request.Note.Any(char.IsControl))
            throw new Rule("请核对工厂、操作号、版本并填写 4 至 300 字说明");
        if(request.Action!="保存")
        {
            if(request.Profile!=null)throw new Rule("复核或恢复时不能变更原方案");
            return null;
        }
        var p=request.Profile ?? throw new Rule("请选择行业方案");
        var selection=new IndustrySelection(p.Code,p.Mode,p.Unit,p.Options);
        var plan=IndustryCatalog.Resolve(selection);
        return selection with { Options=plan.Template.Optional.Where(p.Options.Contains).ToArray() };
    }
}
