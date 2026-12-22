namespace Hegu.MES.Domain;

public sealed record SalesAccount(string Customer,string Product,int Remaining,decimal Balance,long Revision)
{
    public void Ship(string customer,string product,int qty,int? replacementLimit)
    {
        if(customer!=Customer || product!=Product)throw new Rule("出货客户或产品与销售单不符");
        if(qty<=0 || qty>(replacementLimit??Remaining))
            throw new Rule(replacementLimit.HasValue?"超出待补发数量":"超出销售单待交数量",409);
    }

    public void Register(string kind,decimal amount,long revision)
    {
        if(revision!=Revision)throw new Rule("发货、退货或收款已变化，请刷新",409);
        if(amount<=0 || decimal.Round(amount,2)!=amount)throw new Rule("金额须为正数，最多两位小数");
        if(kind=="收款" ? amount>Balance : kind!="退款" || amount > -Balance)
            throw new Rule("收款或退款金额超过订单余额");
    }
}
