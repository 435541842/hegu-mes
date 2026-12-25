namespace Hegu.MES.Domain;

using System.Collections.Immutable;

public sealed record IndustryTemplate(string Code, string Name, ImmutableArray<string> Units, ImmutableArray<string> Steps,
    ImmutableArray<string> Checks, ImmutableArray<string> IntermediateChecks, ImmutableArray<string> PhotoChecks, ImmutableArray<string> Required,
    ImmutableArray<string> Optional, ImmutableArray<string> Gaps);

public sealed record IndustrySelection(string Code, string Mode, string Unit, string[] Options);

public sealed record IndustryPlan(IndustryTemplate Template, string Mode, string Unit, string[] Modules,
    string[] Pending);

public static class IndustryCatalog
{
    // Only validated production policies can be used by execution. Configuration selects a target, never a live policy.
    public static IndustryTemplate Production { get; } = Food();
    public static IndustrySelection Default => new("food","自主生产","箱",[]);
    public static string[] Modes => ["自主生产","OEM","ODM"];

    private static IndustryTemplate Food() => new("food","食品制造",["箱"],
        ["清场","投料","加工","包装","放行"],["清场","首袋喷码","巡检","终检"],
        ["清场","巡检","终检"],["清场","首袋喷码"],["营养成分","过敏原","包装核验"],
        ["冷链暂存","半成品追溯"],[]);

    public static IndustryTemplate[] Templates => [
        Food(),
        new("cosmetics","化妆品制造",["kg","L","瓶","支","袋"],
            ["称量","配制","乳化与均质","暂存","灌装","包装","放行"],
            ["清场","料体检验","灌装首件","成品检验","记录审核"],
            ["清场","过程参数","料体检验"],["清场","灌装首件"],
            ["原料与配方备案核对","精密称量","料体容器","灌装核验","清洁消毒"],
            ["稳定性考察","工艺用水监测","实验室管理"],
            ["多单位计量","工艺路线与参数","化妆品专用检验和放行"]),
        new("household","日化制造",["kg","L","瓶","桶","袋"],
            ["称量","调配","暂存","灌装","包装","放行"],
            ["清场","调配检验","灌装首件","成品检验"],
            ["清场","调配检验"],["清场","灌装首件"],
            ["调配参数","料体容器","灌装核验"],
            ["工艺用水监测","包材相容性","实验室管理"],
            ["多单位计量","工艺路线与参数","日化专用检验和放行"])
    ];

    public static IndustryPlan Resolve(IndustrySelection selection)
    {
        var template=Templates.SingleOrDefault(t=>t.Code==selection.Code) ?? throw new Rule("未知行业模板");
        if(!Modes.Contains(selection.Mode) || !template.Units.Contains(selection.Unit))
            throw new Rule("请核对生产模式和计划报工单位");
        var options=selection.Options;
        if(options is null || options.Length>template.Optional.Length ||
           options.Distinct().Count()!=options.Length || options.Any(x=>!template.Optional.Contains(x)))
            throw new Rule("选配项重复或不属于该行业");
        string[] customer=selection.Mode switch
        {
            "OEM"=>["委托订单","客供料隔离"],
            "ODM"=>["委托订单","客供料隔离","客户配方保密"],
            _=>[]
        };
        string[] gaps=customer.Length>0 ? [..template.Gaps,"委托生产与客户隔离"] : [..template.Gaps];
        return new(template,selection.Mode,selection.Unit,
            [..template.Required,..template.Optional.Where(options.Contains),..customer],gaps);
    }
}
