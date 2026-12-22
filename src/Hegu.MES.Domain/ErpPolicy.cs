namespace Hegu.MES.Domain;

public static class ErpPolicy
{
    public static readonly string[] Inbound=["material","vendor","customer","purchase","sale","work"];
    public static readonly string[] Outbound=["inventory","completion","delivery","finance","purchaseStatus"];
    public static readonly string[] Adapters=["标准 JSON","金蝶网关","用友网关"];
    public const int MaxAttempts=5;
    public static int Delay(int attempts)=> Math.Min(900,5 << Math.Clamp(attempts-1,0,7));
    public static void CheckScopes(string[]? scopes)
    {
        if(scopes is not {Length:>0 and <=11} || scopes.Distinct().Count()!=scopes.Length ||
           scopes.Any(s=>!Inbound.Contains(s) && !Outbound.Contains(s))) throw new Rule("请选择有效且不重复的接口范围");
    }
    public static (string Action,string Role,string Fields) Command(string topic)=>topic switch
    {
        "material"=>("material","data","code name unit kind days kg"),
        "vendor"=>("vendorSave","buyer","supplier contact phone certificate valid enabled revision"),
        "customer"=>("customerSave","sales","customer contact phone address credit days enabled revision"),
        "purchase"=>("poCreate","buyer","material supplier zone qty due price"),
        "sale"=>("sell","sales","product customer qty due version"),
        "work"=>("planOrder","leader","product line day qty sale"),
        _=>throw new Rule("不支持该 ERP 单据")
    };
    public static string CheckEvidence(string topic,decimal expected,decimal? received,string? currency)
    {
        if(topic=="finance" && currency!="CNY")return "凭证币种不符";
        return expected==received ? "" : topic=="finance" ? "凭证金额不符" : "业务数量不符";
    }
}
