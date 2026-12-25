namespace Hegu.MES.Application;

using System.Globalization;

public static class ProcessDesign
{
    public static void Check(Guid id,string factory,string note,int revision)
    {
        if(id==Guid.Empty || revision<0 || !ProcessRoute.Text(factory,40) ||
            !ProcessRoute.Text(note,300) || note.Length<4)
            throw new Rule("请核对工厂、操作号、版本和 4 至 300 字说明");
    }

    static decimal Number(string s)
    {
        if(!ProcessRoute.Text(s,18) || !decimal.TryParse(s,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,out var value))throw new Rule("参数阈值须为十进制数");
        return value;
    }

    public static ProcessRoute Build(RouteRequest request,string[] devices)
    {
        if(request.Steps is not { Length: >=1 and <=32 } || request.Steps.Any(s=>
            s==null || s.Limits is not {Length: >=1 and <=12} || s.Limits.Any(l=>l==null)))
            throw new Rule("请核对工序数量和参数明细");
        var route=new ProcessRoute(request.Name,request.Steps.Select(s=>new ProcessStep(s.Name,s.Device,s.Mode,
            s.MinimumSeconds,s.Limits.Select(p=>new ProcessLimit(p.Name,p.Unit,Number(p.Min),Number(p.Target),Number(p.Max))).ToArray())).ToArray());
        route.Validate(devices);
        return route;
    }
}
