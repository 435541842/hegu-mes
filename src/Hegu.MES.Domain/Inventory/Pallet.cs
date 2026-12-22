namespace Hegu.MES.Domain;

public sealed record Pallet(string Code,string Bin,decimal Quantity,int Revision)
{
    public void Verify(string origin,int revision)
    {
        if(Quantity<=0 || origin!=Bin || revision!=Revision)
            throw new Rule("托盘位置或数量已变更，请重新扫描",409);
    }
    public decimal Pick(decimal qty,bool finished)
    {
        if(qty<=0 || qty>Quantity || finished && decimal.Truncate(qty)!=qty)
            throw new Rule("请核对下架数量，成品须整箱下架");
        return Quantity-qty;
    }
    public static void ValidateBin(string zone,string targetZone,int free,bool enabled)
    {
        if(zone!=targetZone)throw new Rule("目标库位与库存仓区不符");
        if(!enabled||free<=0)throw new Rule("目标库位已停用或无空位",409);
    }
}
