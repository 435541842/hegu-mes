namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Storage(IOperationRequest? input)
    {
        var repo=store.Storage;
        string Scan(string field)
        {
            var value=p.Need(field);
            Require(value.Length<=64 && !value.Any(char.IsControl),"编码过长或包含控制符");
            return value;
        }
        var reason=p.Need("note");
        if(input is ReplenishRequest rule)
        {
            Require(lot=="" && batch=="" && wo=="" && qty==0 && rule.Enabled.HasValue,"请核对拣货位设置");
            StorageAutomation.Thresholds(rule.Minimum,rule.Target);
            note=$"{Scan("bin")} · {Scan("material")} · {rule.Minimum} → {rule.Target} · {(rule.Enabled==true?"启用":"停用")} · {reason}";
            await repo.SetRule(id,rule);
            return;
        }
        if(input is CancelStorageRequest cancel)
        {
            Require(lot=="" && batch=="" && wo=="" && qty==0 && cancel.Verified,"须先核实设备已停止且实物与账面相符");
            note=Scan("task")+" · 已现场核实 · "+reason;
            await repo.Cancel(id,Scan("task"));
            return;
        }
        if(input is BinRequest bin)
        {
            Require(lot=="" && batch=="" && wo=="" && qty==0 && bin.Enabled.HasValue &&
                bin.Slots is >=1 and <=10000 && bin.Route is >=1 and <=999999 && bin.Cycle is >=1 and <=365 &&
                bin.Zone is "原料库" or "冷库" or "包材库" or "成品库","请核对仓区、托位数、路径顺序及盘点周期");
            note=Scan("bin")+" · "+Scan("warehouse")+" / "+Scan("area")+" / "+Scan("rack")+" · "+reason;
            await repo.Configure(bin,actor);
            return;
        }
        if(input is not PalletRequest r || (lot=="")== (batch=="") || r.Qty==null || qty<0)
            throw new Rule("请指定唯一的库存批号及有效数量");
        var pallet=Scan("pallet");
        var origin=action=="wmsPut"?"":Scan("origin");
        var destination=action is "wmsPut" or "wmsMove"?Scan("destination"):"";
        var task=p.Str("task");
        Require(task=="" || action is "wmsPick" or "wmsMove","任务只能从原作业确认");
        var finished=batch!="";
        WarehouseLot? item=null;
        if(finished)
        {
            Require(!IsIntermediate && b.Str("state")=="已放行" && !await store.Dispatch.Quarantined(batch),"只能操作已放行且未隔离的成品");
            Require(qty==decimal.Truncate(qty) && action!="wmsCount","成品按整箱操作，差异须按成品追溯流程核查");
        }
        else
        {
            item=await store.Inventory.Lock(lot);
            var stock=await store.Stock.LockLot(lot,false);
            Require(!stock.Frozen && !stock.Expired && !await store.Inventory.HasPending(lot),"冻结、过期或盘点待复核，不能操作托盘");
        }
        decimal before=0,after=qty;
        decimal? counted=null;
        if(action=="wmsPut")
        {
            Require(qty>0 && r.Revision==0,"请使用新托盘码并输入正数");
            var total=finished?b.Num("qty")-b.Num("shipped"):item!.OnHand;
            await repo.CheckAvailable(lot,batch,total-qty);
        }
        else
        {
            var current=await repo.Lock(pallet,lot,batch);
            current.Verify(origin,r.Revision);
            before=current.Quantity;
            if(action=="wmsTask")
            {
                Require(id.Length<=64 && !id.Any(char.IsControl),"任务操作号无效");
                var channel=Scan("channel");
                destination=channel=="AGV"?Scan("destination"):p.Str("destination");
                StorageAutomation.TaskQuantity(current,channel,destination,qty,finished);
                await repo.Dispatch(id,channel,current,destination,qty);
                response["task"]=id;
                note=$"{channel} · {pallet} · {origin} → {destination} · {reason}";
                return;
            }
            await repo.Complete(id,action,pallet,task,destination,qty);
            if(action=="wmsMove")
                Require(qty==before && origin!=destination,"移库按整托办理，目标库位不能与原库位相同");
            else if(action=="wmsPick")after=current.Pick(qty,finished);
            else
            {
                counted=qty;after=before;
                var draft=item!.Count(id,item.Revision,item.OnHand-before+qty,reason,false);
                note=$"托盘 {pallet} · {origin} · 账面 {before} · 实盘 {qty} · {reason}";
                await Event();logged=true;
                await store.Inventory.SaveCount(draft);
                response["status"]=draft.Status;
                response["difference"]=draft.Difference;
            }
        }
        await repo.Save(id,action,pallet,lot,batch,origin,destination,before,after,counted);
        if(!logged)note=$"{pallet} · {origin} → {destination} · {reason}";
        response["pallet"]=pallet;
        response["remaining"]=after;
    }
}
