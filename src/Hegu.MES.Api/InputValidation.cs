using FluentValidation;
using System.Text.Json;
using System.Text.Json.Nodes;

sealed class InputError(IReadOnlyDictionary<string, string[]> fields) : Rule(fields.First().Value[0])
{
    public IReadOnlyDictionary<string, string[]> Fields { get; } = fields;
}

static class Input
{
    public static T Check<T>(this IValidator<T> validator, T value)
    {
        var result = validator.Validate(value);
        if (!result.IsValid)
            throw new InputError(result.Errors.GroupBy(e => JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName))
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray()));
        return value;
    }

    // Match the case-sensitive keys used for permission checks and receipt hashes.
    static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = false };
    public static T Read<T>(JsonObject body, params ReadOnlySpan<string> optionalNumbers)
    {
        // Old forms send empty strings for cleared optional numeric controls.
        JsonObject? copy = null;
        foreach (var key in optionalNumbers)
        {
            if (body[key] == null || body.Str(key) != "") continue;
            copy ??= body.DeepClone().AsObject();
            copy.Remove(key);
        }
        try { return (copy ?? body).Deserialize<T>(Wire)!; }
        catch (JsonException ex)
        {
            var key = ex.Path?.TrimStart('$', '.');
            throw new InputError(new Dictionary<string, string[]> { [string.IsNullOrEmpty(key) ? "body" : key] = ["字段类型或格式不正确"] });
        }
    }
}

sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(x => x.Login).NotEmpty().WithMessage("请输入账号").MaximumLength(200).WithMessage("账号过长");
        RuleFor(x => x.Code).MaximumLength(6).WithMessage("验证码最长 6 位");
        RuleFor(x => x.Password).MaximumLength(200).WithMessage("密码过长");
    }
}
sealed class ExportValidator : AbstractValidator<ExportRequest>
{
    public ExportValidator()
    {
        RuleFor(x => x.Id).Must(id => Guid.TryParseExact(id, "D", out _)).WithMessage("无效任务编号");
        RuleFor(x => x.Kind).NotEmpty().WithMessage("请选择报表");
        RuleFor(x => x.Format).NotEmpty().WithMessage("请选择文件格式");
        RuleFor(x => x.Line).InclusiveBetween(0, 15).WithMessage("产线无效");
    }
}
sealed class ControlValidator : AbstractValidator<TransferControl>
{
    public ControlValidator()
    {
        RuleFor(x => x.Op).NotEmpty().WithMessage("请选择任务操作");
        RuleFor(x => x.Stage).NotEmpty().WithMessage("请刷新任务阶段");
        RuleFor(x => x.Attempt).NotNull().WithMessage("请提供任务执行次数").GreaterThanOrEqualTo(0).WithMessage("任务执行次数无效");
        RuleFor(x => x.Note).NotEmpty().WithMessage("请填写确认说明").MaximumLength(200).WithMessage("说明过长").When(x => x.Op?.Trim() == "确认");
    }
}

sealed class BatchValidator : AbstractValidator<BatchRequest>
{
    public BatchValidator()
    {
        RuleFor(x => x.Batch).NotEmpty().WithMessage("请填写成品批号").MaximumLength(200).WithMessage("批号过长");
        RuleFor(x => x.Qty).Must(n => n is >= 1 and <= 10000000 && n == decimal.Truncate(n)).WithMessage("数量须为 1 至 10000000 的整数").Unless(x=>x is FeedRequest {Weighing:not null});
        RuleFor(x => ((FeedRequest)x).Lot).NotEmpty().WithMessage("请填写物料批号").When(x => x is FeedRequest);
        RuleFor(x => ((ShipmentRequest)x).Customer).NotEmpty().WithMessage("请选择客户").When(x => x is ShipmentRequest);
        RuleFor(x => ((OfflineScanRequest)x).Grant).NotEmpty().WithMessage("缺少离线授权").When(x => x is OfflineScanRequest);
        RuleFor(x => ((OfflineScanRequest)x).Occurred).NotEmpty().WithMessage("缺少扫码时间").When(x => x is OfflineScanRequest);
    }

    public BatchRequest? Parse(string action, JsonObject body)
    {
        BatchRequest? request = action switch
        {
            "feed" or "reserve" => Input.Read<FeedRequest>(body),
            "sync" => Input.Read<OfflineScanRequest>(body),
            "report" => Input.Read<ReportRequest>(body, "scrap", "loose"),
            "ship" => Input.Read<ShipmentRequest>(body),
            "pack" or "label" or "release" => Input.Read<BatchRequest>(body),
            _ => null
        };
        if(request is FeedRequest {Weighing:not null} && (action!="feed" || request.Qty is <=0 or >10000000 || decimal.Round(request.Qty,3)!=request.Qty))
            throw new Rule("称量仅限在线投料，数量须为正数且不超过三位小数");
        return request == null ? null : this.Check(request);
    }
}

sealed class WarehouseValidator : AbstractValidator<IOperationRequest>
{
    static bool Filled(string? text) => text?.Trim().Length is > 0 and <= 200;
    static bool Quantity(decimal n) => n is > 0 and <= 10000000 && decimal.Round(n, 3) == n;

    public WarehouseValidator()
    {
        When(x => x is ReceiveRequest, () =>
        {
            RuleFor(x => ((ReceiveRequest)x).Material).Must(Filled).WithMessage("请选择物料");
            RuleFor(x => ((ReceiveRequest)x).Supplier).Must(Filled).WithMessage("请填写供应商");
            RuleFor(x => ((ReceiveRequest)x).Lot).Must(s => s == null || s.Trim().Length <= 200).WithMessage("物料批号过长");
            RuleFor(x => ((ReceiveRequest)x).Qty).Must(Quantity).WithMessage("收货数量应为正数且最多三位小数");
        });
        When(x => x is SupplierReturnRequest, () =>
        {
            RuleFor(x => ((SupplierReturnRequest)x).Lot).Must(Filled).WithMessage("缺少物料批号");
            RuleFor(x => ((SupplierReturnRequest)x).Qty).Must(Quantity).WithMessage("退货数量应为正数且最多三位小数");
            RuleFor(x => ((SupplierReturnRequest)x).Mode).Must(s => s is "退货" or "换货").WithMessage("请选择退货或换货");
            RuleFor(x => ((SupplierReturnRequest)x).Slip).Must(Filled).WithMessage("请填写退货单号，最多 200 字");
            RuleFor(x => ((SupplierReturnRequest)x).Note).Must(Filled).WithMessage("请填写退货原因，最多 200 字");
        });
        When(x => x is ReplacementRequest, () =>
        {
            RuleFor(x => ((ReplacementRequest)x).ReturnId).Must(Filled).WithMessage("请指定原换货记录");
            RuleFor(x => ((ReplacementRequest)x).Slip).Must(Filled).WithMessage("请填写送货单号，最多 200 字");
            RuleFor(x => ((ReplacementRequest)x).Qty).Must(Quantity).WithMessage("到货数量应为正数且最多三位小数");
            RuleFor(x => ((ReplacementRequest)x).Made).Must(Filled).WithMessage("请填写生产日期");
        });
        When(x => x is StageWipRequest, () =>
        {
            RuleFor(x => ((StageWipRequest)x).Batch).Must(Filled).WithMessage("请选择生产批次");
            RuleFor(x => ((StageWipRequest)x).Zone).Must(s => s is "原料库" or "冷库").WithMessage("请选择暂存仓区");
        });
        When(x => x is ReleaseWipRequest, () =>
        {
            RuleFor(x => ((ReleaseWipRequest)x).Batch).Must(Filled).WithMessage("请选择生产批次");
            RuleFor(x => ((ReleaseWipRequest)x).Lot).Must(Filled).WithMessage("请扫描半成品标签");
            RuleFor(x => ((ReleaseWipRequest)x).Qty).InclusiveBetween(1, 10000000).WithMessage("请填写留样数量");
        });
        When(x => x is MoveRequest, () =>
        {
            RuleFor(x => ((MoveRequest)x).Lot).Must(Filled).WithMessage("缺少物料批号");
            RuleFor(x => ((MoveRequest)x).Zone).Must(Filled).WithMessage("请选择目标仓区");
            RuleFor(x => ((MoveRequest)x).Note).Must(Filled).WithMessage("请填写移库原因");
        });
        When(x => x is CountRequest, () =>
        {
            RuleFor(x => ((CountRequest)x).Lot).Must(Filled).WithMessage("缺少物料批号");
            RuleFor(x => ((CountRequest)x).Qty).Must(q => q == 0 || q.HasValue && Quantity(q.Value)).WithMessage("实盘数量应为非负数且最多三位小数");
            RuleFor(x => ((CountRequest)x).Note).Must(s => s == null || s.Trim().Length <= 200).WithMessage("差异原因最多 200 字");
        });
        When(x => x is ReviewRequest, () =>
        {
            RuleFor(x => ((ReviewRequest)x).Lot).Must(Filled).WithMessage("缺少物料批号");
            RuleFor(x => ((ReviewRequest)x).Count).Must(Filled).WithMessage("请选择盘点记录");
            RuleFor(x => ((ReviewRequest)x).Decision).Must(Filled).WithMessage("请选择审核意见");
            RuleFor(x => ((ReviewRequest)x).Note).Must(Filled).WithMessage("请填写复核原因");
        });
        When(x => x is TransferMaterialRequest, () =>
        {
            RuleFor(x => ((TransferMaterialRequest)x).Batch).Must(Filled).WithMessage("缺少成品批号");
            RuleFor(x => ((TransferMaterialRequest)x).Lot).Must(Filled).WithMessage("缺少物料批号");
            RuleFor(x => ((TransferMaterialRequest)x).Target).Must(Filled).WithMessage("请选择领用设备");
            RuleFor(x => ((TransferMaterialRequest)x).Qty).Must(Quantity).WithMessage("数量应为正数且最多三位小数");
        });
    }
}

sealed class CommandInputs : ICommandInputs
{
    readonly BatchValidator batch = new();
    readonly WarehouseValidator warehouse = new();

    public IOperationRequest? Parse(string action, JsonObject body)
    {
        switch (action)
        {
            case "overviewRule": return Input.Read<OverviewRuleRequest>(body);
            case "overviewAct": return Input.Read<OverviewActionRequest>(body);
            case "hrEmployee": return Input.Read<EmployeeRequest>(body);
            case "hrSkill": return Input.Read<SkillRequest>(body);
            case "hrRoster": return Input.Read<RosterRequest>(body);
            case "hrTime": return Input.Read<TimeRequest>(body);
            case "hrRate": return Input.Read<RateRequest>(body);
            case "hrClose": return Input.Read<PayRequest>(body);
            case "hrExport": return Input.Read<PayExportRequest>(body);
            case "apsLine": return Input.Read<LaneRequest>(body);
            case "apsPublish": return Input.Read<PublishRequest>(body);
            case "plmFacts": return Input.Read<FoodFactsRequest>(body);
            case "plmCreate": return Input.Read<DesignRequest>(body);
            case "plmTrial": return Input.Read<DesignActionRequest>(body);
            case "plmSubmit": return Input.Read<DesignActionRequest>(body);
            case "plmReview": return Input.Read<DesignActionRequest>(body);
            case "plmRelease": return Input.Read<DesignActionRequest>(body);
            case "plmRetire": return Input.Read<DesignActionRequest>(body);
            case "plmWithdraw": return Input.Read<DesignActionRequest>(body);
            case "qSpec": return Input.Read<QualitySpecRequest>(body);
            case "qInspect": return Input.Read<SamplingRequest>(body);
            case "qPlan": return Input.Read<ResolutionRequest>(body);
            case "qApprove": return Input.Read<ResolutionRequest>(body);
            case "qExecute": return Input.Read<ResolutionRequest>(body);
            case "qVerify": return Input.Read<ResolutionRequest>(body);
            case "qDispose": return Input.Read<SampleDisposalRequest>(body);
            case "ioBind": return Input.Read<BindRequest>(body);
            case "machineSave": return Input.Read<MachineRequest>(body);
            case "serviceLog": return Input.Read<ServiceRequest>(body);
            case "repairOpen": return Input.Read<RepairRequest>(body);
            case "repairAssign": return Input.Read<RepairRequest>(body);
            case "repairFinish": return Input.Read<RepairRequest>(body);
            case "repairAccept": return Input.Read<RepairRequest>(body);
            case "stopLog": return Input.Read<StopRequest>(body);
            case "stopEnd": return Input.Read<StopRequest>(body);
            case "spareSave": return Input.Read<SpareRequest>(body);
            case "sparePost": return Input.Read<SparePostRequest>(body);
            case "oeeSave": return Input.Read<ShiftOutputRequest>(body);
            case "wmsRule": return Input.Read<ReplenishRequest>(body);
            case "wmsCancel": return Input.Read<CancelStorageRequest>(body);
            case "wmsBin": return Input.Read<BinRequest>(body);
            case "wmsTask" or "wmsPut" or "wmsPick" or "wmsMove" or "wmsCount": return Input.Read<PalletRequest>(body);
            case "customerSave": return Input.Read<CustomerRequest>(body);
            case "salesPrice": return Input.Read<SellingPriceRequest>(body);
            case "sell": return Input.Read<SellRequest>(body);
            case "salesReturn": return Input.Read<CustomerReturnRequest>(body);
            case "collection": return Input.Read<CollectionRequest>(body);
            case "postPayable": return Input.Read<PayableRequest>(body);
            case "payment" or "invoice": return Input.Read<VoucherRequest>(body);
            case "costInput": return Input.Read<CostInputRequest>(body);
            case "groupCreate": return Input.Read<GroupNodeRequest>(body);
            case "groupGrant": return Input.Read<FactoryGrantRequest>(body);
            case "groupCatalog": return Input.Read<GroupCatalogRequest>(body);
            case "groupImport": return Input.Read<GroupDecisionRequest>(body);
            case "groupPlan": return Input.Read<GroupPlanRequest>(body);
            case "groupAccept": return Input.Read<GroupDecisionRequest>(body);
            case "groupRoute": return Input.Read<GroupRouteRequest>(body);
            case "groupShip": return Input.Read<GroupShipRequest>(body);
            case "groupReceive": return Input.Read<GroupDecisionRequest>(body);
            case "groupBack": return Input.Read<GroupDecisionRequest>(body);
            case "energyMeter": return Input.Read<MeterRequest>(body);
            case "energyRead": return Input.Read<MeterReadingRequest>(body);
            case "energyRate": return Input.Read<EnergyRateRequest>(body);
            case "energyPost": return Input.Read<EnergyPostRequest>(body);
            case "costPool": return Input.Read<CostPoolRequest>(body);
            case "costClose" or "costReopen": return Input.Read<CostPeriodRequest>(body);
            case "costRun": return Input.Read<CostRunRequest>(body);
            case "vendorSave": return Input.Read<VendorRequest>(body);
            case "inquire": return Input.Read<InquiryRequest>(body);
            case "quote": return Input.Read<QuoteRequest>(body);
            case "matchBill": return Input.Read<BillRequest>(body);
            case "incomingCheck": return Input.Read<IncomingRequest>(body);
            case "poCreate": return Input.Read<PurchaseRequest>(body);
            case "poApprove" or "poReject" or "poCancel" or "poClose": return Input.Read<PurchaseDecision>(body);
            case "poReceive": return Input.Read<PurchaseReceipt>(body);
            case "sale": return Input.Read<SaleRequest>(body);
            case "cancelSale": return Input.Read<CancelSaleRequest>(body);
            case "planOrder": return Input.Read<PlanOrderRequest>(body);
            case "movePlan": return Input.Read<MovePlanRequest>(body);
            case "capacity": return Input.Read<CapacityRequest>(body);
            case "standards": return Input.Read<StandardsRequest>(body);
        }
        IOperationRequest? input = action switch
        {
            "receive" => Input.Read<ReceiveRequest>(body),
            "supplierReturn" => Input.Read<SupplierReturnRequest>(body),
            "replacement" => Input.Read<ReplacementRequest>(body),
            "stageWip" => Input.Read<StageWipRequest>(body),
            "releaseWip" => Input.Read<ReleaseWipRequest>(body),
            "move" => Input.Read<MoveRequest>(body),
            "count" => Input.Read<CountRequest>(body),
            "review" => Input.Read<ReviewRequest>(body),
            "issue" or "return" or "remainder" => Input.Read<TransferMaterialRequest>(body),
            _ => null
        };
        return input == null ? batch.Parse(action, body) : warehouse.Check(input);
    }
}
