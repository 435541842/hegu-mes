namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Sourcing(IOperationRequest? input)
    {
        Require(wo == "" && batch == "" && (input is IncomingRequest || lot == ""), "请核对协同单据");
        var repo = store.Purchasing;
        string Field(string key, int max = 80)
        {
            var value = p.Need(key);
            Require(value.Length <= max && !value.Any(char.IsControl), $"字段 {key} 过长或格式错误");
            return value;
        }
        var reason = Field("note", 300);
        Require(input is InquiryRequest || qty == 0, "请核对数量");
        switch (input)
        {
            case VendorRequest vendor:
                Require(vendor.Enabled != null && vendor.Revision >= 0, "请指定供应商状态和版本");
                var name = Field("supplier");
                Field("phone", 40); Field("contact"); Field("certificate");
                var valid = PlanDay(vendor.Valid, true);
                Require(vendor.Enabled == false || valid >= DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8)), "资质过期不能启用");
                await repo.SaveVendor(vendor, actor, valid);
                await store.Inventory.Partner("供应商", name);
                note = $"{name} · {(vendor.Enabled == true ? "启用" : "停用")} · {valid:yyyy-MM-dd} · {reason}";
                break;
            case InquiryRequest inquiry:
                var material = Field("material");
                var kind = await store.Catalog.MaterialKind(material);
                Require(kind is not ("" or "半成品"), "请选择外购物料");
                var code = Code("RFQ");
                qty = WarehousePolicy.DecimalValue(p.Need("qty"),3,false);
                await repo.Inquire(code,material,qty,WarehousePolicy.Zone(Field("zone"),kind),PlanDay(inquiry.Due),actor,reason);
                response["inquiry"] = code;
                note = $"{code} · {material} · {reason}";
                break;
            case QuoteRequest quote:
                var offer = Code("QT");
                var price = WarehousePolicy.DecimalValue(p.Need("price"),4,false);
                await repo.Quote(offer,Field("inquiry"),Field("supplier"),price,PlanDay(quote.Delivery),PlanDay(quote.Valid),actor,reason);
                response["offer"] = offer;
                note = $"{offer} · {quote.Inquiry} · {quote.Supplier} · {reason}";
                break;
            case IncomingRequest:
                var verdict = Field("verdict");
                Require(verdict is "合格" or "不合格", "请选择合格或不合格");
                var report = Field("report");
                await repo.Inspect(Field("lot"), verdict, report, actor, reason);
                response["verdict"] = verdict;
                note = $"{verdict} · {report} · {reason}";
                break;
            case BillRequest bill:
                var amount = bill.Claimed;
                Require(p.Str("claimed") != "", "请填写供应商对账金额");
                var status = await repo.Match(Field("po"),Field("snapshot",256),bill.Previous,amount,Field("reference"),actor,reason);
                response["status"] = status;
                note = $"{bill.Po} · {status} · {bill.Reference} · {reason}";
                break;
            default: throw new Rule("请检查协同操作");
        }
    }
}
