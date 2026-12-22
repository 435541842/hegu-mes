namespace Hegu.MES.Domain;

public sealed record AccountsPayable(bool Matched, bool Current, decimal Posted, decimal Paid, decimal Invoiced)
{
    public void Validate(string kind, decimal amount)
    {
        if (!Matched) throw new Rule("请先完成最新采购对账，处理收货或退换差异", 409);
        if (kind == "确认")
        {
            if (Current) throw new Rule("此对账记录已确认应付",409);
            return;
        }
        if (!Current) throw new Rule("请先确认最新应付金额",409);
        if (amount <= 0 || amount != decimal.Round(amount,2)) throw new Rule("金额须为正数，最多两位小数");
        decimal limit = kind switch
        {
            "付款" => Posted - Paid,
            "退款" => Paid,
            "发票" => Posted - Invoiced,
            "红字" => Invoiced,
            _ => throw new Rule("请核对凭证类型")
        };
        if (amount > limit) throw new Rule("超出可登记余额，请刷新核对付款及发票记录");
    }
}
