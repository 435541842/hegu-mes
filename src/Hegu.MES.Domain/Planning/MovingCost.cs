namespace Hegu.MES.Domain;

// Quantity includes line-side stock until consumption. Null amount means unvalued.
public sealed class MovingCost
{
    public decimal Quantity { get; private set; }
    public decimal? Amount { get; private set; } = 0;
    public decimal? Price => Quantity > 0 ? Amount / Quantity : null;

    public void Add(decimal qty, decimal? amount)
    {
        if (qty <= 0 || amount < 0) throw new Rule("成本入账数量或金额无效");
        Amount = Quantity < 0 ? null : Amount + amount;
        Quantity += qty;
        if (Quantity == 0) Amount = 0;
    }

    public decimal? Take(decimal qty)
    {
        if (qty <= 0) throw new Rule("成本出账数量无效");
        var value = qty > Quantity ? null : qty == Quantity ? Amount : Price * qty;
        Quantity -= qty;
        Amount = Quantity == 0 ? 0 : Amount - value;
        return value;
    }
}

public sealed class CostBook
{
    public Dictionary<string,MovingCost> Stocks { get; } = new();
    public Dictionary<string,Dictionary<string,MovingCost>> Used { get; } = new();

    public MovingCost Stock(string material)
    {
        if (!Stocks.TryGetValue(material,out var pool)) Stocks[material]=pool=new();
        return pool;
    }

    public void Consume(string batch,string material,decimal qty)
    {
        if (!Used.TryGetValue(batch,out var uses)) Used[batch]=uses=new();
        if (!uses.TryGetValue(material,out var part)) uses[material]=part=new();
        var pool=Stock(material);
        if(qty>0) part.Add(qty,pool.Take(qty));
        else if(qty<0) pool.Add(-qty,part.Take(-qty));
    }

    public decimal? ProcessAmount(string batch,decimal? conversion)
    {
        if(!Used.TryGetValue(batch,out var uses) || !uses.Values.Any(x=>x.Quantity>0))return null;
        return uses.Values.Aggregate(conversion,(sum,line)=>sum+line.Amount);
    }
}
