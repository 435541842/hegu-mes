namespace Hegu.MES.Domain;

public sealed record MaterialMovement(string Batch, string Lot, string Device, decimal Quantity)
{
    private void Validate()
    {
        if (string.IsNullOrWhiteSpace(Batch) || string.IsNullOrWhiteSpace(Lot) || string.IsNullOrWhiteSpace(Device))
            throw new Rule("请核对批次、物料批号和设备");
        if (Quantity <= 0 || decimal.Round(Quantity, 3) != Quantity || Quantity > 10000000)
            throw new Rule("请核对物料数量，最多三位小数");
    }

    public decimal AfterIssue(MaterialLot lot, bool assignedElsewhere)
    {
        Validate();
        lot.EnsureIssuable(Quantity, assignedElsewhere);
        return lot.OnHand - Quantity;
    }

    public void CheckRemainder(decimal consumed, bool issued)
    {
        Validate();
        if (Quantity >= consumed) throw new Rule("请核对已开包实投余量，不能全额退回");
        if (!issued) throw new Rule("领用记录不存在");
    }
}
