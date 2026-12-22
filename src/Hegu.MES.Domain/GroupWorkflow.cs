namespace Hegu.MES.Domain;

public static class GroupWorkflow
{
    public static bool Code(string? code)=>code is {Length:>=2 and <=24} && code[0] is >= 'A' and <= 'Z' &&
        code.All(c=>c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-');

    public static string Next(string kind,string status,string action,bool origin,bool destination,bool reject)
    {
        if(origin==destination || origin!=(action is "groupShip" or "groupBack"))throw new Rule("只允许单据指定工厂处理",403);
        return (kind,status,action,origin) switch
        {
            ("标准","待处理","groupImport",false)=>reject?"已拒绝":"已应用",
            ("计划","待处理","groupAccept",false)=>reject?"已拒绝":"已排产",
            ("调拨","待处理","groupShip",true)=>reject?"已取消":"在途",
            ("调拨","在途","groupReceive",false)=>reject?"退回中":"已收货",
            ("调拨","退回中","groupBack",true) when !reject=>"已退回",
            _=>throw new Rule("工厂、单据状态或操作不匹配，请刷新",409)
        };
    }
}
