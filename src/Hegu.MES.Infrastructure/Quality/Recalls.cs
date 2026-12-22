namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;

// CommandExecution locks the batch before any shipping, release or recall mutation.
static class Recalls
{
    public static async Task<(string, int)> Apply(Db db, JsonObject p, string action, JsonObject b, string actor, string id,
        Func<string, int, Task> record)
    {
        var batch = p.Need("batch");
        var reason = p.Need("note");
        var recall = action == "recallHold" ? id : p.Need("recall");
        var revision = 1;
        var qty = 0;
        var message = reason;
        if (action == "recallHold")
        {
            if (b.Str("state") is not ("已结批" or "待放行" or "已放行")) throw new Rule("仅支持已结批成品，在产风险请先停线并冻结物料");
            if (await db.Exists("select 1 from recalls where batch=@batch and status<>'已排除'", new { batch }))
                throw new Rule("本批次已隔离或召回", 409);
            await record(message, 0);
            await db.Exec("""
              insert into recalls(id,batch,opened_by,reason,last_by,last_note)
              values(@id,@batch,@actor,@reason,@actor,@reason)
              """, new { id, batch, actor, reason });
            await db.Exec("insert into recall_shipments(recall,shipment,recovered) select @id,s.id,coalesce((select sum(qty) from sale_returns r where r.shipment=s.id),0) from shipments s where s.batch=@batch", new { id, batch });
        }
        else
        {
            revision = p.Int("revision");
            var item = await db.Get("""
              select * from recalls where id=@recall and batch=@batch and revision=@revision
              and status in ('隔离中','召回中') for update
              """, new { recall, batch, revision });
            var status = item.Str("status");
            var current = new RecallCase(status, item.Str("opened_by"), item.Str("confirmed_by"), item.Str("isolated_at") != "");
            if (action is "recallConfirm" or "recallClear")
            {
                status = current.Review(actor, action == "recallConfirm");
                if (status == "召回中")
                    await db.Exec("update recalls set confirmed_by=@actor where id=@recall", new { actor, recall });
            }
            else
            {
                current.RequireConfirmed();
                if (action == "recallIsolate")
                {
                    qty = (int)(b.Num("qty") - b.Num("shipped"));
                    if (!int.TryParse(p.Str("qty"), out var counted) || counted != qty) throw new Rule("请核实未出货数量，账实不一致时不得确认");
                    if (await db.Exec("""
                      update recalls set isolated_by=@actor,isolation=@reason,isolated_at=now()
                      where id=@recall and isolated_at is null
                      """, new { actor, reason, recall }) != 1) throw new Rule("已核对厂内隔离数量", 409);
                    message = $"厂内隔离 {qty} 箱 · {reason}";
                }
                else if (action == "recallClose")
                {
                    current.CheckClosure(actor);
                    if (await db.Exists("""
                      select 1 from shipments s left join recall_shipments x on s.id=x.shipment and x.recall=@recall
                      where s.batch=@batch and (x.notified_at is null or x.recovered+x.disposed<>s.qty)
                      """, new { batch, recall })) throw new Rule("仍有未通知或未核销的出货单");
                    status = "已结案";
                }
                else
                {
                    var slip = p.Need("slip");
                    var row = await db.Get("""
                      select x.*,s.qty from recall_shipments x join shipments s on x.shipment=s.id
                      where x.recall=@recall and s.batch=@batch and s.slip=@slip for update of x
                      """, new { recall, batch, slip });
                    var shipment = row.Str("shipment");
                    if (action == "recallNotify")
                    {
                        if (row.Str("notified_at") != "") throw new Rule("已登记通知", 409);
                        await db.Exec("""
                          update recall_shipments set notified_by=@actor,notified_at=now(),evidence=@reason
                          where shipment=@shipment and recall=@recall
                          """, new { actor, reason, shipment, recall });
                    }
                    else
                    {
                        qty = p.Int("qty");
                        RecallCase.CheckRecovery(row.Str("notified_at") != "", row.Num("qty"), row.Num("recovered"), row.Num("disposed"), qty);
                        await db.Exec("""
                          update recall_shipments set recovered=recovered+@received,disposed=disposed+@disposed
                          where shipment=@shipment and recall=@recall
                          """, new { shipment, recall, received = action == "recallReceive" ? qty : 0, disposed = action == "recallDispose" ? qty : 0 });
                    }
                    message = slip + " · " + reason;
                }
            }
            await db.Exec("""
              update recalls set status=@status,revision=revision+1,last_by=@actor,last_note=@message,updated=now()
              where id=@recall
              """, new { status, actor, message, recall });
            revision++;
            await record(message, qty);
        }
        await db.Exec("insert into recall_history(id,recall,revision) values(@id,@recall,@revision)", new { id, recall, revision });
        return (message, qty);
    }
}
