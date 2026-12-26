namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
using System.Security.Cryptography;

sealed partial class CommandExecution(ICommandSession store, Staff staff, ICommandInputs inputs)
{
    string actor => staff.Login;
    string role => store.AuthorizedRole ?? staff.Role;
    static string Code(string prefix) => prefix + "-" + DateTime.UtcNow.AddHours(8).ToString("yyMMdd") + "-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
    static void Require(bool ok, string msg) { if (!ok) throw new Rule(msg); }
    string action = "", id = "", device = "", hash = "", wo = "", batch = "", lot = "", note = "", sourceDevice = "";
    string? original;
    decimal qty;
    int Units => qty is >= 1 and <= 10000000 && qty == decimal.Truncate(qty) ? (int)qty : throw new Rule("请输入有效正整数 qty");
    JsonObject p = new(), response = new(), b = new();
    bool logged;
    IndustryProgress? industry;

    async Task Available(string target)
    {
        var l = await store.Production.LockLine(wo);
        await store.Identity.Available(l.Int("id"), target);
    }

    void Registered(string target) => Require(LinePolicy.Devices(b["config"]?["stations"]?.ToString() ?? "投料岗=D01|包装岗=D02").Contains(target), "该设备未绑定当前产线，请核对批次配置");
    ProductionBatch Batch => new(batch, b.Str("state"), b.Num("qty"), b.Num("packed"), b.Num("labeled"), b.Num("shipped"));
    BatchLimit Limit => b["rules"]?["strict"]?.GetValue<bool>() == true
        ? new BatchLimit(DateTimeOffset.TryParse(b.Str("due"), out var due) ? due : null,
            b["rules"]?["mode"]?.ToString() == "数量" ? b["rules"]!["limit"]!.GetValue<decimal>() : null)
        : default;
    void Running() => Batch.EnsureRunning();
    async Task<MaterialLot> ValidLot()
    {
        // Feed only mutates the locked allocation. Concurrent readers can validate
        // the same lot, while a warehouse edit or freeze still conflicts.
        var l = await store.Stock.LockLot(lot, action == "feed");
        l.EnsureUsable(b["bom"]!.AsArray().Select(item => item!.ToString()));
        return l;
    }
    async Task Event()
    {
        await store.Audit.Append(id, action, actor, staff.Name, device, sourceDevice, wo, batch, lot, qty, note, hash, original);
    }
    async Task EventWithNote(string message, int count)
    {
        note = message; qty = count;
        await Event();
    }

    Task Print(int count, string trigger) =>
        IsIntermediate ? Task.CompletedTask : store.Printing.Queue(batch, trigger, count);
    async Task NoIssues()
    {
        await store.Dispatch.LockInputs(batch);
        foreach (var balance in await store.Dispatch.InputBalances(batch)) balance.EnsureCleared();
        await store.Quality(batch).CheckStep(action);
    }
    public async Task<JsonObject> Run(string operation, JsonObject body)
    {
        action = operation; p = body;
        Permissions.Authorize(role, action);
        id = p.Need("id"); device = p.Need("device"); var signature = p.ToJsonString();
        hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(signature)));
        await store.Audit.LockOperation(id);
        var previous = await store.Audit.FindReceipt(id);
        if (previous != null)
        {
            // Checking a lost receipt takes the original scan lock. A committed scan
            // wins. If no scan exists the check consumes its ID, fencing late arrivals.
            if (action == "checkfeed" && previous.Str("action") == "feed" &&
                previous.Str("actor") == actor && previous.Str("hash") == hash)
            {
                var reversed = await store.Audit.Reversed(id);
                return new JsonObject { ["id"] = id, ["ok"] = true, ["recorded"] = !reversed, ["reversed"] = reversed };
            }
            if (action == "sync" && previous.Str("action") == "hold" && previous.Str("actor") == actor
                && previous.Str("hash") == hash && previous["result"]?["syncReview"] != null)
                return previous["result"]!.AsObject();
            if (previous.Str("actor") != actor || previous.Str("action") != action || previous.Str("hash") != hash)
                throw new Rule("操作号冲突，请核对原记录", 409);
            var prior = previous["result"]!.AsObject();
            if (action is "feed" or "sync" && await store.Audit.Reversed(id))
                prior["reversed"] = true;
            return prior;
        }
        // Decode new operations only after receipt lookup. Historic retries must keep their exact signature.
        var input = inputs.Parse(action, p);
        var request = input as BatchRequest;
        var transfer = input as TransferMaterialRequest;
        wo = p.Str("wo");
        batch = request?.Batch.Trim() ?? transfer?.Batch.Trim() ?? p.Str("batch");
        lot = (request as FeedRequest)?.Lot.Trim() ?? transfer?.Lot.Trim() ?? p.Str("lot");
        note = request?.Note?.Trim() ?? p.Str("note");
        sourceDevice = device;

        qty = request?.Qty ?? transfer?.Qty ?? p.Num("qty");
        Require(decimal.Round(qty, 3) == qty && Math.Abs(qty) <= 10000000, "数量超出范围或超过三位小数");
        response = new JsonObject { ["id"] = id, ["ok"] = true };
        // Lock by batch before taking allocation/stock locks, including when finalising a batch.

        if (batch != "")
        {
            b = await store.Production.LockBatch(batch, concurrentFeed: action == "feed");
            wo = b.Str("wo");
            if (b.Flag("routed")) industry=await store.Production.CheckRoute(batch,action,p.Str("grant")!="",lot,qty);
            if (LineCase.SuspendedCommand(action)) await store.Production.RequireRunningLine(wo);
            if (action is "stock" or "stageWip" or "release" or "releaseWip" or "ship")
                Require(!await store.Production.MissingIngredient(batch), "必需物料净耗不足，请核查本批及上游半成品");
            if (IsIntermediate && action is "release" or "ship" or "stock" or "pack" or "label" or "print" or "recallHold")
                throw new Rule("半成品请办理暂存、质检放行或冻结，不可作为成品流转");
            if (action is "stageWip" or "releaseWip" or "release" or "ship" or "pack" or "label" or "print" or "printcheck" or "reroute" or "stock" &&
                await store.Dispatch.Quarantined(batch))
                throw new Rule("批次已隔离或召回，禁止流转");
        }
        if (action is "incomingCheck" or "close" or "split" or "release" or "releaseWip" or "stageWip" or "stock"
            or "feed" or "sync" or "issue" or "reserve" or "pack" or "label" or "report" or "confirm" or "print")
            await store.Qms.Gate(action,batch,lot,p.Str("verdict"));
        if (role == "leader" && action is "undoFeed" or "adjustReport" or "deviceFault" or "deviceRestore" or "review" or "reconcile" or "handover" or "correct")
        {
            if (!(staff.IsDemo ? await store.Identity.SupervisorEnabled() : staff.Emergency))
                throw new Rule("主管尚未获得核账、交接与纠正权限", 403);
        }
        if (action is "feed" or "sync" or "reserve" or "pack" or "label" or "report" or "confirm" or "correct")
            await store.Quality(batch).CheckStep(action);
        if (action is "feed" or "report" or "reserve")
        {
            Registered(device);
            // A replay of an offline report is backed by the original, already checked grant.
            if(action!="report" || p.Str("grant")=="")
                await store.Production.CheckInstructions(batch,device,action,staff);
            if (action != "report" || p.Str("grant") == "") Limit.CheckTime(DateTimeOffset.UtcNow);
            if (action is "feed" or "reserve") Limit.CanFeed(b.Num("qty"));
        }

        switch (action)
        {
            case "recallHold" or "recallConfirm" or "recallClear" or "recallIsolate" or "recallNotify" or "recallReceive" or "recallDispose" or "recallClose" or "policy" or "incidentClaim" or "incidentNote" or "deviceFault" or "deviceRestore" or "scannerStart" or "scannerFinish" or "trialStart" or "trialFinish" or "schedule" or "undoFeed" or "adjustReport" or "shiftSubmit" or "shiftAccept" or "checkfeed": await Operations(); break;
            case "businessImport" or "import" or "weight" or "caseWeight" or "material" or "product" or "supervisor" or "configure": await Catalog(); break;
            case "stageWip" or "releaseWip": await Intermediate(input); break;
            case "supplierReturn" or "replacement" or "partner" or "move" or "count" or "review" or "receive": await Warehouse(input); break;
            case "overviewRule" or "overviewAct": await Overview(input); break;
            case "hrEmployee" or "hrSkill" or "hrRoster" or "hrTime" or "hrRate" or "hrClose" or "hrExport": await Workforce(input); break;
            case "apsLine" or "apsPublish": await Scheduling(input); break;
            case "plmFacts" or "plmCreate" or "plmTrial" or "plmSubmit" or "plmReview" or "plmRelease" or "plmRetire" or "plmWithdraw": await Development(input); break;
            case "qSpec" or "qInspect" or "qPlan" or "qApprove" or "qExecute" or "qVerify" or "qDispose": await ManageQuality(input); break;
            case "ioBind": await BindDevice((BindRequest)input!); break;
            case "machineSave" or "serviceLog" or "repairOpen" or "repairAssign" or "repairFinish" or "repairAccept" or "stopLog" or "stopEnd" or "spareSave" or "sparePost" or "oeeSave": await Equipment(input); break;
            case "wmsRule" or "wmsTask" or "wmsCancel" or "wmsBin" or "wmsPut" or "wmsPick" or "wmsMove" or "wmsCount": await Storage(input); break;
            case "customerSave" or "salesPrice" or "sell" or "salesReturn" or "collection": await Sales(input); break;
            case "groupCreate" or "groupGrant" or "groupCatalog" or "groupImport" or "groupPlan" or "groupAccept" or "groupRoute" or "groupShip" or "groupReceive" or "groupBack": await Group(input); break;
            case "energyMeter" or "energyRead" or "energyRate" or "energyPost": await Energy(input); break;
            case "postPayable" or "payment" or "invoice" or "costInput" or "costRun" or "costPool" or "costClose" or "costReopen": await Finance(input); break;
            case "vendorSave" or "inquire" or "quote" or "matchBill" or "incomingCheck": await Sourcing(input); break;
            case "poCreate" or "poApprove" or "poReject" or "poCancel" or "poClose" or "poReceive": await Purchasing(input); break;
            case "sale" or "cancelSale" or "planOrder" or "movePlan" or "capacity" or "standards": await Planning(input); break;
            case "order" or "start": await Orders(); break;
            case "freeze" or "remainder" or "issue": await Materials(); break;
            case "return" or "correct" or "handover" or "feed" or "reserve": await Allocation((request as FeedRequest)?.Weighing); break;
            case "hold" or "sync" or "settle" or "reconcile": await Offline(); break;
            case "report" or "confirm": await Reporting(); break;
            case "inspect" or "remedy" or "recheck": await Inspection(); break;
            case "close" or "split": await Completion(); break;
            case "stock" or "print" or "printer" or "printcheck" or "reroute" or "printed": await Printing(); break;
            case "pack" or "label": await Packaging(); break;
            case "release" or "ship": await Dispatch(); break;
            default: throw new Rule("不支持的操作");
        }
        var receipt = response.ToJsonString();
        // Online feed has no event-dependent child rows or ERP update triggers.
        // Persist its final receipt on insert, without a second write to the audit log.
        if (action == "feed" && !logged)
            await store.Audit.Append(id, action, actor, staff.Name, device, sourceDevice, wo, batch, lot,
                qty, note, hash, original, receipt);
        else
        {
            if (!logged) await Event();
            await store.Audit.SaveReceipt(id, receipt);
        }
        return response;
    }
}
