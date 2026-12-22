namespace Hegu.MES.Domain;

public sealed record SupplierReturn(string Id, string Slip, string Lot, string Mode, string Material,
    string Supplier, string Zone, decimal Remaining)
{
    public decimal AfterReceipt(decimal quantity)
    {
        if (Mode != "换货") throw new Rule("仅换货单可登记到货");
        if (Remaining <= 0) throw new Rule("本单已全部到货", 409);
        if (quantity <= 0 || quantity > Remaining || quantity != decimal.Round(quantity, 3))
            throw new Rule("到货数量须大于零且不能超过待到货量，最多三位小数");
        return Remaining - quantity;
    }
}
