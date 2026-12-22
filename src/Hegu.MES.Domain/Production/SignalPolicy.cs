namespace Hegu.MES.Domain;

public static class SignalPolicy
{
    public static bool Weight(decimal? v)=>v==null || v is >=0 and <=100000000 && decimal.Round(v.Value,3)==v;
    public static void Validate(DateTimeOffset observed,DateTimeOffset now,long? total,long? rejects,bool? running,decimal? grams,string? fault)
    {
        if(observed>now.AddSeconds(30) || observed<now.AddDays(-30))throw new Rule("采样时间超出范围，请检查设备时钟");
        if(fault!=null)
        {
            if(fault is not ("通信失败" or "数据异常") || total!=null || rejects!=null || running!=null || grams!=null)
                throw new Rule("异常样本不能携带测量值");
            return;
        }
        if(total==null && rejects==null && running==null && grams==null)throw new Rule("采样数据为空");
        if(total is <0 or >9007199254740991 || rejects is <0 || (rejects!=null && (total==null || rejects>total)))
            throw new Rule("计数或不良累计值无效");
        if(!Weight(grams))throw new Rule("重量应为非负克数，最多三位小数");
    }
}
