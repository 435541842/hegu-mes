namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed class Sales(Db db):ISales
{
    public async Task Customer(CustomerRequest request,string actor)
    {
        var args=new {name=request.Customer.Trim(),contact=request.Contact.Trim(),phone=request.Phone.Trim(),
            address=request.Address.Trim(),request.Credit,request.Days,request.Enabled,request.Revision,actor,note=request.Note.Trim()};
        var affected=await db.Exec(request.Revision==0?"""
            insert into customers(name,contact,phone,address,credit,days,enabled,revision,editor,note)
            values(@name,@contact,@phone,@address,@credit,@days,@enabled,1,@actor,@note) on conflict do nothing
            """:"""
            update customers set contact=@contact,phone=@phone,address=@address,credit=@credit,days=@days,
              enabled=@enabled,revision=revision+1,editor=@actor,updated=now(),note=@note
              where name=@name and revision=@revision
            """,args);
        if(affected!=1)throw new Rule("客户已存在或资料已变更，请刷新",409);
    }

    async Task Active(string customer)
    {
        if(!await db.Exists("select 1 from customers where name=@customer and enabled for update",new {customer}))
            throw new Rule("客户未建档或已停用");
    }

    public async Task Price(SellingPriceRequest r,DateOnly valid,string actor)
    {
        var customer=r.Customer.Trim();
        await Active(customer);
        if(await db.Exec("""
            insert into selling_prices(customer,product,version,price,valid,actor,note)
            select @customer,@product,@version+1,@price,@valid,@actor,@note from products
            where code=@product and rules->>'wipMaterial' is null and @version=(
              select coalesce(max(version),0) from selling_prices where customer=@customer and product=@product)
            """,new {customer,product=r.Product.Trim(),r.Price,r.Version,valid,actor,note=r.Note.Trim()})!=1)
            throw new Rule("请选择成品并核对当前报价版本",409);
    }

    public async Task Contract(string code,SellRequest r,DateOnly due,string actor)
    {
        var customer=r.Customer.Trim();
        await db.Get("select code from sales_orders where code=@code for update",new {code});
        if(!string.IsNullOrWhiteSpace(r.Sale) && await db.Exists("""
            with recursive work(wo) as (
              select wo from sales_plans where sale=@code
              union select o.code from orders o join work w on o.parent=w.wo)
            select 1 from work w join batches b on b.wo=w.wo join shipments s on s.batch=b.code
            """,new {code}))
            throw new Rule("关联工单已出货，请先核对旧单，按未交数量另开销售单",409);
        await Active(customer);
        if(await db.Exec("""
            insert into sale_terms(sale,customer,product,version,days,actor,note)
            select s.code,s.customer,s.product,p.version,c.days,@actor,@note from sales_orders s
            join customers c on c.name=s.customer join selling_prices p on p.customer=s.customer and p.product=s.product
            where s.code=@code and not s.cancelled and s.customer=@customer and s.product=@product
            and s.qty=@qty and s.due=@due and p.valid>=current_date and p.version=@version
            and not exists(select 1 from selling_prices v where v.customer=p.customer and v.product=p.product and v.version>p.version)
            on conflict do nothing
            """,new {code,customer,product=r.Product.Trim(),r.Qty,due,r.Version,actor,note=r.Note.Trim()})!=1)
            throw new Rule("请核对原销售单、最新价格或有效期，已确认的订单不能重新定价",409);
    }

    // Serialize all order movements before obtaining a fresh aggregate snapshot.
    async Task<JsonObject> Lock(string sale)
    {
        await db.Get("select code from sales_orders where code=@sale and not cancelled for update",new {sale});
        return await db.Get("select * from sale_totals where code=@sale and price is not null",new {sale});
    }
    static SalesAccount Account(JsonObject row)=>new(row.Str("customer"),row.Str("product"),(int)row.Num("remaining"),row.Num("balance"),(long)row.Num("revision"));

    public async Task<string> LinkShipment(string id,string batch,string customer,int units,string sale,string exchange)
    {
        var planned=await db.Scalar("""
            with recursive chain(code,parent) as (
              select o.code,o.parent from orders o join batches b on o.code=b.wo where b.code=@batch
              union select o.code,o.parent from orders o join chain c on o.code=c.parent)
            select sp.sale from chain c join sales_plans sp on sp.wo=c.code
            join sales_orders so on so.code=sp.sale for update of so
            """,new {batch});
        // Pricing a legacy plan and shipping from it must observe each other's commits.
        if(planned!="" && await db.Exists("select 1 from sale_terms where sale=@planned",new {planned}))
        {
            if(sale!="" && sale!=planned)throw new Rule("批次已关联其他销售订单");
            sale=planned;
        }
        if(sale=="")
        {
            if(exchange!="" || await db.Exists("select 1 from customers where name=@customer",new {customer}))
                throw new Rule("已建档客户须填写已定价销售单号");
            return "";
        }
        var row=await Lock(sale);
        await Active(customer);
        int? limit=null;
        if(exchange!="")
        {
            var r=await db.Get("""
                select r.qty-coalesce((select sum(s.qty) from sale_dispatch e join shipments s on e.shipment=s.id where e.exchange=r.code),0) remaining
                from sale_returns r join sale_dispatch d on d.shipment=r.shipment where r.code=@exchange and d.sale=@sale and r.kind='换货'
                """,new {exchange,sale});
            limit=(int)r.Num("remaining");
        }
        var product=await db.Scalar("select product from batches where code=@batch",new {batch});
        Account(row).Ship(customer,product,units,limit);
        await db.Exec("insert into sale_dispatch(shipment,sale,exchange) values(@id,@sale,nullif(@exchange,''))",new {id,sale,exchange});
        return sale;
    }

    public async Task<string> Return(CustomerReturnRequest r,string code,string actor)
    {
        var args=new {slip=r.Slip.Trim(),batch=r.Batch.Trim()};
        var sale=await db.Scalar("select sale from sales_delivery where slip=@slip and batch=@batch",args);
        await Lock(sale);
        if(await db.Exec("""
            insert into sale_returns(code,shipment,kind,qty,reference,actor,note)
            select @code,id,@kind,@qty,@reference,@actor,@note from sales_delivery
            where slip=@slip and batch=@batch and eligible>=@qty on conflict do nothing
            """,new {code,args.batch,args.slip,r.Kind,r.Qty,reference=r.Reference.Trim(),actor,note=r.Note.Trim()})!=1)
            throw new Rule("退换超出原出货余量，或退回凭证已登记",409);
        return sale;
    }

    public async Task Collect(CollectionRequest r,DateOnly booked,string actor)
    {
        var sale=r.Sale.Trim();
        var row=await Lock(sale);
        Account(row).Register(r.Kind,r.Amount,r.Revision);
        if(!await db.Exists("select 1 from sales_delivery where sale=@sale and at::date<=@booked",new {sale,booked}))
            throw new Rule("凭证日期不能早于首次出货");
        if(await db.Exec("""
            insert into collections(operation,sale,kind,amount,reference,booked,actor,note)
            values(@id,@sale,@kind,@amount,@reference,@booked,@actor,@note) on conflict do nothing
            """,new {id=r.Id.Trim(),sale,r.Kind,r.Amount,reference=r.Reference.Trim(),booked,actor,note=r.Note.Trim()})!=1)
            throw new Rule("收款或退款凭证重复",409);
    }
}
