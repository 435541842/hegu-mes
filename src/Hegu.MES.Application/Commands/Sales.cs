namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Sales(IOperationRequest? input)
    {
        Require(lot=="" && (input is CustomerReturnRequest || batch=="" && wo==""),"请核对销售单据");
        var repo=store.Sales;
        string Field(string key,int max=100)
        {
            var value=p.Need(key);
            Require(value.Length<=max&&!value.Any(char.IsControl),"请核对字段 "+key);
            return value;
        }
        Field("note",300);
        Require(input is SellRequest or CustomerReturnRequest || qty==0,"请核对单据数量");
        switch(input)
        {
            case CustomerRequest customer:
                Field("contact");Field("phone",40);Field("address",240);
                Require(customer.Enabled!=null && customer.Days is >=0 and <=3650 && p.Str("days")!=""
                    && p.Str("credit")!="" && customer.Credit is >=0 and <=1000000000000m
                    && decimal.Round(customer.Credit,2)==customer.Credit,"请核对额度、账期及合作状态");
                var name=Field("customer",120);
                await repo.Customer(customer,actor);
                await store.Inventory.Partner("客户",name);
                note="维护客户 · "+name;
                break;
            case SellingPriceRequest price:
                WarehousePolicy.DecimalValue(p.Need("price"),4,false);
                Field("customer",120);Field("product");
                await repo.Price(price,PlanDay(price.Valid),actor);
                note="销售定价 · "+price.Customer+" · "+price.Product;
                break;
            case SellRequest order:
                var existing=p.Str("sale");
                var code=existing==""?Code("SD"):existing;
                var due=PlanDay(order.Due,existing!="");
                var customerName=Field("customer",120);
                var product=Field("product");
                if(existing=="")await store.Development.EnsureAvailable(product);
                if(existing=="")await store.Planning.CreateSale(code,customerName,product,Units,due);
                await repo.Contract(code,order,due,actor);
                response["sale"]=code;
                note="销售确认 · "+code+" · "+customerName;
                break;
            case CustomerReturnRequest returned:
                Field("slip");Field("batch");Field("reference",80);
                Require(returned.Kind is "退货" or "换货" && Units>0,"请核对售后类型");
                Require(!await store.Dispatch.Quarantined(batch),"涉及隔离或召回，须走召回流程");
                var reference=Code("SR");
                response["sale"]=await repo.Return(returned,reference,actor);
                response["returnCode"]=reference;
                note=returned.Kind+"隔离 · "+returned.Slip+" · "+reference;
                break;
            case CollectionRequest receipt:
                Field("sale");Field("reference",80);
                var booked=PlanDay(receipt.Booked,true);
                Require(booked<=DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8)),"收款或退款日期不能晚于今天");
                await repo.Collect(receipt,booked,actor);
                note="客户"+receipt.Kind+" · "+receipt.Sale;
                break;
            default:throw new Rule("未知销售操作");
        }
    }
}
