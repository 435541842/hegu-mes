namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

sealed partial class GroupStore
{
    async Task<JsonObject> Ship(JsonObject body,string lot)
    {
        var material=body["material"]!.AsObject();
        var qty=body.Num("amount");
        await new Inventory(db).Lock(lot);
        await new StockRepository(db).LockLot(lot,false);
        var (balance,expired)=await new Inventory(db).ReadBalance(lot);
        balance.EnsureCleared();
        if(expired)throw new Rule("批次已过期");
        var row=await db.One("""
            select l.code lot,l.supplier,l.made,l.expires,l.zone,@qty qty
            from lots l join materials m on m.code=l.material
             join storage_stock s on s.kind='物料' and s.source=l.code
            where l.code=@lot and to_jsonb(m)=@spec::jsonb and s.blocked is null and s.staging>=@qty
             and not exists(select 1 from wip_lots where lot=l.code)
             and not exists(select 1 from incoming_lots where lot=l.code and verdict not in ('合格','历史批次'))
            """,new{lot,qty,spec=material.ToJsonString()});
        if(row==null)throw new Rule("请核对物料、批号、质检状态与未上架数量，半成品不可跨厂调拨",409);
        await db.Exec("update lots set qty=qty-@qty where code=@lot",new{lot,qty});
        return row;
    }

    async Task<JsonObject> Receive(JsonObject doc)
    {
        var shipment=doc["shipment"]!.AsObject();
        var material=doc["payload"]!["material"]!.AsObject();
        var origin=await db.Scalar($"select quote_ident(space) from {hub}.group_nodes where code=@origin",new{origin=doc.Str("origin")});
        if(!await db.Exists($"""
            select 1 from {origin}.lots where code=@lot and not frozen and expires>=current_date and not {origin}.group_frozen(@lot,true) for share
            """,new{lot=shipment.Str("lot")}))throw new Rule("来源批次已冻结或过期，请退回或等待复核",409);
        var lot="TR-"+doc.Str("ticket");
        var qty=shipment.Num("qty");
        if(await db.Exec("""
            insert into lots(code,material,supplier,made,expires,frozen,received,qty,zone,received_at)
            select @lot,code,@supplier,@made::date,@expires::date,true,@qty,@qty,@zone,clock_timestamp()
            from materials m where to_jsonb(m)=@spec::jsonb on conflict do nothing
            """,new{lot,qty,spec=material.ToJsonString(),supplier=shipment.Str("supplier"),zone=shipment.Str("zone"),
                made=shipment.Str("made"),expires=shipment.Str("expires")})!=1)
            throw new Rule("接收厂物料定义已变化或批号重复",409);
        await db.Exec("""
            insert into group_inbound values(@lot,@space,@source,@ticket);
            insert into q_tasks(stage,target,item,version)
              select stage,@lot,item,version from q_current where item=@material and stage='IQC' and enabled;
            """,new{lot,space=await db.Scalar($"select space from {hub}.group_nodes where code=@origin",new{origin=doc.Str("origin")}),
                source=shipment.Str("lot"),ticket=doc.Str("ticket"),material=material.Str("code")});
        await new Inventory(db).Partner("供应商",shipment.Str("supplier"));
        return new(){["lot"]=lot,["qty"]=qty};
    }

    async Task<JsonObject> Return(JsonObject doc)
    {
        var shipment=doc["shipment"]!.AsObject();
        var lot=shipment.Str("lot");
        var qty=shipment.Num("qty");
        await new Inventory(db).Lock(lot);
        if(await db.Exists("select 1 from stock_counts where lot=@lot and status='待确认'",new{lot}))
            throw new Rule("原批号盘点待确认",409);
        await db.Exec("update lots set qty=qty+@qty where code=@lot",new{lot,qty});
        return new(){["lot"]=lot,["qty"]=qty};
    }
}
