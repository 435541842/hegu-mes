namespace Hegu.MES.Domain;

public sealed record Effectiveness(decimal? Availability,decimal? Performance,decimal? Quality,decimal? Oee,bool Abnormal)
{
    static decimal? Percent(decimal n,decimal d)=>d>0?decimal.Round(100*n/d,2,MidpointRounding.AwayFromZero):null;

    public static Effectiveness Calculate(decimal planned,decimal lost,decimal ideal,int total,int rejects)
    {
        if(planned<=0 || lost<0 || lost>planned || ideal<=0 || total<0 || rejects<0 || rejects>total)
            throw new Rule("请核对生产时间、理想节拍、总数量及不良数量");
        var running=planned-lost;
        var conflict=running==0 && total>0;
        return new(Percent(running,planned),Percent(total*ideal,running),Percent(total-rejects,total),
            conflict?null:Percent((total-rejects)*ideal,planned),total*ideal>running);
    }
}

public sealed record RepairJob(string Status,string Assignee,string Finisher,int Revision)
{
    public string Transition(string action,string actor,int expected,string decision)
    {
        if(expected!=Revision)throw new Rule("维修单已变化，请刷新",409);
        return (action,Status) switch
        {
            ("repairAssign","待派工" or "维修中")=>"维修中",
            ("repairFinish","维修中")=>actor==Assignee?"待验收":throw new Rule("仅派工指定的维修人可完工",403),
            ("repairAccept","待验收") when actor==Finisher=>throw new Rule("请另一位有权人员验收维修结果",403),
            ("repairAccept","待验收") when decision=="通过"=>"已验收",
            ("repairAccept","待验收") when decision=="返工"=>"维修中",
            _=>throw new Rule("当前状态不能执行该维修操作",409)
        };
    }
}
