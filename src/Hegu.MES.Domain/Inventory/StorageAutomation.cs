namespace Hegu.MES.Domain;

public static class StorageAutomation
{
    public static void Thresholds(decimal? minimum,decimal? target)
    {
        if(minimum is not decimal low || target is not decimal high || low<0 || high<=low || high>10000000
           || low!=decimal.Round(low,3) || high!=decimal.Round(high,3))
            throw new Rule("请填写非负下限及更高的目标量，最多三位小数，目标量不超过一千万");
    }

    public static void TaskQuantity(Pallet pallet,string channel,string destination,decimal qty,bool finished)
    {
        if(channel is not ("AGV" or "RFID" or "电子标签"))throw new Rule("请选择有效的仓储通道");
        if(channel=="AGV" ? destination=="" || destination==pallet.Bin : destination!="")
            throw new Rule("仅 AGV 移库需要填写不同的目标库位");
        if(channel=="电子标签")pallet.Pick(qty,finished);
        else if(qty!=pallet.Quantity)throw new Rule("AGV 和 RFID 任务按整托办理");
    }

    public static void Match(string channel,string action,string status,string destination,string scanned,decimal planned,decimal actual)
    {
        if(status!="待扫码确认" || planned!=actual || destination!=scanned ||
           !((channel=="AGV" && action=="wmsMove") || (channel=="电子标签" && action=="wmsPick")))
            throw new Rule("请按已回报的任务核对作业类型、目标库位和数量",409);
    }
}
