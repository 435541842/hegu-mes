namespace Hegu.MES.Infrastructure;

using System.Text.Json;

sealed class PlanningRepository(Db db) : IPlanning
{
    public async Task CreateSale(string sale,string customer,string product,int quantity,DateOnly due)
    {
        if(await db.Exec("""
          insert into sales_orders(code,customer,product,qty,due)
          select @sale,@customer,code,@quantity,@due from products where code=@product and rules->>'wipMaterial' is null
          """,new {sale,customer,product,quantity,due})!=1) throw new Rule("销售订单只能选择已建档成品");
    }

    async Task LockSale(string sale)
    {
        if(!await db.Exists("select code from sales_orders where code=@sale and not cancelled for update",new {sale}))
            throw new Rule("销售订单不存在或已取消",409);
    }
    public async Task Cancel(string sale)
    {
        await LockSale(sale);
        if(await db.Exists("select 1 from sales_plans where sale=@sale union all select 1 from sale_dispatch where sale=@sale",new {sale})) throw new Rule("已排产或已发货的销售订单不可直接取消",409);
        await db.Exec("update sales_orders set cancelled=true where code=@sale",new {sale});
    }
    public async Task Schedule(string wo,string product,int line,DateOnly day,int quantity,string? sale)
    {
        if(sale!=null)
        {
            await LockSale(sale);
            // Take a fresh READ COMMITTED snapshot after waiting for a concurrent scheduler.
            if(!await db.Exists("""
              select 1 from sales_progress where code=@sale and product=@product and remaining>=@quantity
              """,new {sale,product,quantity})) throw new Rule("产品不匹配或销售订单剩余数量不足，请刷新",409);
        }
        if(await db.Exec("""
           insert into orders(code,line,product,plan,day)
           select @wo,l.id,p.code,@quantity,@day from lines l cross join products p where l.id=@line and p.code=@product
           """,new {wo,line,product,quantity,day})!=1) throw new Rule("产线或配方不存在");
        if(sale!=null) await db.Exec("insert into sales_plans(wo,sale,qty) values(@wo,@sale,@quantity)",new {wo,sale,quantity});
    }
    public async Task Move(string wo,int line,DateOnly day,int previousLine,DateOnly previousDay)
    {
        if(await db.Exec("""
          update orders set line=@line,day=@day where code=@wo and line=@previousLine and day=@previousDay
          and state='待开工' and exists(select 1 from lines where id=@line)
          """,new {wo,line,day,previousLine,previousDay})!=1) throw new Rule("工单已开工、原排期已变更或产线不存在",409);
    }
    public async Task Capacity(int line,DateOnly day,int boxes)
    {
        if(await db.Exec("""
          insert into line_capacity(line,day,boxes) select id,@day,@boxes from lines where id=@line
          on conflict(line,day) do update set boxes=excluded.boxes
          """,new {line,day,boxes})!=1) throw new Rule("产线不存在");
    }
    public async Task<string[]> Components(string product)
    {
        var row=await db.Get("select bom from products where code=@product for update",new {product});
        return row["bom"]!.Deserialize<string[]>()!;
    }
    public async Task Standards(string product,Dictionary<string,decimal> rates,bool preferred)
    {
        var json=JsonSerializer.Serialize(rates);
        if(await db.Exec("""
          update products set rules=jsonb_set(rules,'{rates}',@json::jsonb)
          where code=@product and (coalesce(rules->'rates','{}')='{}' or rules->'rates'=@json::jsonb)
          """,new {product,json})!=1) throw new Rule("已有用量标准，变更请另建配方版本",409);
        if(preferred && await db.Exec("""
          insert into planning_recipe(material,product)
          select rules->>'wipMaterial',code from products where code=@product and rules->>'wipMaterial' is not null
          on conflict(material) do update set product=excluded.product
          """,new {product})!=1) throw new Rule("仅半成品可指定生产配方");
    }
}
