namespace Hegu.MES.Domain;

public static class DeskPolicy
{
    public static readonly string[] Kinds = ["orders","qc","stock","purchase"];
    public static readonly string[] Columns = ["kind","code","name","status","day","place","qty","reference"];
    public static string[] Widgets(bool scoped) => scoped
        ? ["links","views","lines"] : ["links","views","metrics","charts","progress"];

    public static void ValidateLayout(string[]? widgets,string[]? links,bool scoped,Func<string,bool> allowed)
    {
        if(widgets is not {Length:>0} || widgets.Distinct().Count()!=widgets.Length ||
            widgets.Except(Widgets(scoped)).Any()) throw new Rule("请至少保留一个可用组件，组件不能重复");
        WorkspaceMenu.Check(links,"standard",key=>key!="home" && allowed(key));
    }

    public static void ValidateColumns(string[]? columns)
    {
        if(columns==null || !columns.Contains("code") || columns.Except(Columns).Any() ||
            columns.Distinct().Count()!=columns.Length) throw new Rule("请保留编号列并检查重复或未知列");
    }

    public static void CheckRange(DateOnly? from,DateOnly? to,decimal? min,decimal? max)
    {
        if(from>to || min<0 || max<0 || min>max || from==DateOnly.MinValue || to==DateOnly.MaxValue)
            throw new Rule("日期或数量区间无效，请检查起止值");
    }
}
