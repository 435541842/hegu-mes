namespace Hegu.MES.Domain;

public sealed record BatchReview(int Version,int Step,string State,string Author,string Reviewer,string Digest)
{
    public string Advance(string action,string actor,string digest,bool complete)
    {
        if(action=="submit")
        {
            if(State is "待质审" or "待终审")throw new Rule("同一批次已有在审记录",409);
            if(State=="已归档" && Digest==digest)throw new Rule("记录没有变化，无需重复归档",409);
            if(!complete)throw new Rule("请先处理完整性检查中的阻断项",409);
            return "待质审";
        }
        if(State is not ("待质审" or "待终审"))throw new Rule("当前记录不在审批中",409);
        if(actor==Author || actor==Reviewer)throw new Rule("提交、质审和终审须由不同账号办理",403);
        if(action=="reject")return "退回";
        if(!complete || digest!=Digest)throw new Rule("批记录已变化或存在阻断项，请退回重编",409);
        return (State,action) switch {
            ("待质审","review")=>"待终审",
            ("待终审","archive")=>"已归档",
            _=>throw new Rule("请按顺序质审和终审",409)
        };
    }

    public static void Observation(string point,decimal? temperature,decimal? humidity)
    {
        if(string.IsNullOrWhiteSpace(point) || point.Length>60 ||
           temperature is null or <-273.15m or >9999.99m || humidity is null or <0 or >100 ||
           Math.Round(temperature.Value,2)!=temperature || Math.Round(humidity.Value,2)!=humidity)
            throw new Rule("请核对测点、温度及相对湿度，最多两位小数");
    }
}
