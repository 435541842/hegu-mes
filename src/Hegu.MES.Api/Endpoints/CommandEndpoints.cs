using Npgsql;
using System.Text.Json.Nodes;

internal static class CommandEndpoints
{
    internal static async ValueTask AdmitScan(HttpContext context)
    {
        if ((context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText != "/api/v1/actions/feed") return;
        var gate = context.RequestServices.GetRequiredService<ScanAdmission>();
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        bool admitted = false;
        try
        {
            var lease = await gate.Enter(context.RequestAborted);
            context.Response.RegisterForDispose(lease);
            admitted = true;
        }
        finally
        {
            var elapsed = (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (!admitted || elapsed >= TransferStorage.Setting("MES_SCAN_LIMIT_MS", 500, 100, 10000))
                context.RequestServices.GetRequiredService<ILogger<ScanAdmission>>()
                    .LogWarning("扫码排队 QueueMs={QueueMs} Admitted={Admitted} {RequestTrace}", elapsed, admitted, context.TraceIdentifier);
        }
    }

    public static void Map(RouteGroupBuilder api, NpgsqlDataSource taskPool)
    {
        async Task<IResult> Execute(string action, JsonObject body, HttpContext c, CommandService service)
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var result = await service.Execute(Staff.Read(c.User), new TerminalIdentity(TerminalRequest.Browser(c), TerminalRequest.Proof(c)), action, body);
            if (action == "feed" && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds > TransferStorage.Setting("MES_SCAN_LIMIT_MS", 500, 100, 10000))
                TransferQueue.Slow(taskPool);
            return Results.Json(result);
        }
        void TypedAction<T>(string action, string summary) where T : notnull =>
            api.MapPost("/actions/" + action, (JsonObject body, HttpContext c, CommandService service) => Execute(action, body, c, service))
                .Accepts<T>("application/json").WithSummary(summary).RequireAuthorization();
        TypedAction<OverviewRuleRequest>("overviewRule","配置运营预警");
        TypedAction<OverviewActionRequest>("overviewAct","跟进运营预警");
        TypedAction<EmployeeRequest>("hrEmployee","维护员工档案");
        TypedAction<SkillRequest>("hrSkill","认定工位技能");
        TypedAction<RosterRequest>("hrRoster","员工排班");
        TypedAction<TimeRequest>("hrTime","登记考勤");
        TypedAction<RateRequest>("hrRate","维护工资单价");
        TypedAction<PayRequest>("hrClose","确认工资核算");
        TypedAction<PayExportRequest>("hrExport","导出工资单");
        TypedAction<LaneRequest>("apsLine","配置调度资源");
        TypedAction<PublishRequest>("apsPublish","发布生产排程");
        TypedAction<FoodFactsRequest>("plmFacts","维护营养与过敏原");
        TypedAction<DesignRequest>("plmCreate","新建研发版本");
        TypedAction<DesignActionRequest>("plmTrial","登记试制");
        TypedAction<DesignActionRequest>("plmSubmit","提交审批");
        TypedAction<DesignActionRequest>("plmReview","质量审批");
        TypedAction<DesignActionRequest>("plmRelease","确认转产");
        TypedAction<DesignActionRequest>("plmRetire","停用产品");
        TypedAction<DesignActionRequest>("plmWithdraw","撤回版本");
        TypedAction<QualitySpecRequest>("qSpec","发布检验标准");
        TypedAction<SamplingRequest>("qInspect","抽样检验");
        TypedAction<ResolutionRequest>("qPlan","提出处置");
        TypedAction<ResolutionRequest>("qApprove","审批处置");
        TypedAction<ResolutionRequest>("qExecute","执行处置");
        TypedAction<ResolutionRequest>("qVerify","验证措施");
        TypedAction<SampleDisposalRequest>("qDispose","留样处置");
        TypedAction<BindRequest>("ioBind","配置采集通道");
        TypedAction<MachineRequest>("machineSave","设备建档");
        TypedAction<ServiceRequest>("serviceLog","点检保养");
        TypedAction<RepairRequest>("repairOpen","故障报修");
        TypedAction<RepairRequest>("repairAssign","维修派工");
        TypedAction<RepairRequest>("repairFinish","维修完工");
        TypedAction<RepairRequest>("repairAccept","维修验收");
        TypedAction<StopRequest>("stopLog","登记停机");
        TypedAction<StopRequest>("stopEnd","确认复机");
        TypedAction<SpareRequest>("spareSave","备件建档");
        TypedAction<SparePostRequest>("sparePost","备件收发");
        TypedAction<ShiftOutputRequest>("oeeSave","登记班次产量");
        TypedAction<ReplenishRequest>("wmsRule","配置拣货位补货");
        TypedAction<PalletRequest>("wmsTask","派发仓储任务");
        TypedAction<CancelStorageRequest>("wmsCancel","核实并撤销仓储任务");
        TypedAction<BinRequest>("wmsBin","配置库位");
        TypedAction<PalletRequest>("wmsPut","托盘上架");
        TypedAction<PalletRequest>("wmsMove","整托移库");
        TypedAction<PalletRequest>("wmsPick","拣货下架");
        TypedAction<PalletRequest>("wmsCount","托盘盘点");
        TypedAction<CustomerRequest>("customerSave","维护客户及信用额度");
        TypedAction<SellingPriceRequest>("salesPrice","发布客户产品价格");
        TypedAction<SellRequest>("sell","按价确认销售单");
        TypedAction<CustomerReturnRequest>("salesReturn","登记隔离退换货");
        TypedAction<CollectionRequest>("collection","登记客户收退款");
        TypedAction<PayableRequest>("postPayable","确认应付及到期日");
        TypedAction<VoucherRequest>("payment","登记实际付款或退款");
        TypedAction<VoucherRequest>("invoice","登记发票或红字凭证");
        TypedAction<CostInputRequest>("costInput","维护标准价、批号价与加工费");
        TypedAction<GroupNodeRequest>("groupCreate","新建组织或工厂");
        TypedAction<FactoryGrantRequest>("groupGrant","工厂数据授权");
        TypedAction<GroupCatalogRequest>("groupCatalog","下发物料与配方");
        TypedAction<GroupDecisionRequest>("groupImport","接收集团标准");
        TypedAction<GroupPlanRequest>("groupPlan","跨厂分派计划");
        TypedAction<GroupDecisionRequest>("groupAccept","承接集团计划");
        TypedAction<GroupRouteRequest>("groupRoute","申请跨厂调拨");
        TypedAction<GroupShipRequest>("groupShip","调拨出库");
        TypedAction<GroupDecisionRequest>("groupReceive","调拨收货");
        TypedAction<GroupDecisionRequest>("groupBack","退回签收");
        TypedAction<MeterRequest>("energyMeter","维护能源表计");
        TypedAction<MeterReadingRequest>("energyRead","抄表与更正");
        TypedAction<EnergyRateRequest>("energyRate","维护能源费率");
        TypedAction<EnergyPostRequest>("energyPost","确认能源费用");
        TypedAction<CostPoolRequest>("costPool","维护月度分摊");
        TypedAction<CostPeriodRequest>("costClose","生产成本结转");
        TypedAction<CostPeriodRequest>("costReopen","反结并生成冲销凭证");
        TypedAction<CostRunRequest>("costRun","生成成本核算快照");
        TypedAction<VendorRequest>("vendorSave", "维护供应商档案");
        TypedAction<InquiryRequest>("inquire", "发起询价");
        TypedAction<QuoteRequest>("quote", "登记含税到仓报价");
        TypedAction<BillRequest>("matchBill", "登记采购对账结果");
        TypedAction<IncomingRequest>("incomingCheck", "来料检验判定");
        TypedAction<PurchaseRequest>("poCreate", "提交采购申请");
        TypedAction<PurchaseDecision>("poApprove", "批准采购单");
        TypedAction<PurchaseDecision>("poReject", "驳回采购单");
        TypedAction<PurchaseDecision>("poCancel", "撤销本人申请");
        TypedAction<PurchaseDecision>("poClose", "短收关闭");
        TypedAction<PurchaseReceipt>("poReceive", "按单分批收货");
        TypedAction<SaleRequest>("sale", "新增销售订单");
        TypedAction<CancelSaleRequest>("cancelSale", "取消未排产销售订单");
        TypedAction<PlanOrderRequest>("planOrder", "排产下达工单");
        TypedAction<MovePlanRequest>("movePlan", "调整待开工工单");
        TypedAction<CapacityRequest>("capacity", "维护产线日产能");
        TypedAction<StandardsRequest>("standards", "补全配方标准用量");
        TypedAction<FeedRequest>("feed", "扫码投料");
        TypedAction<FeedRequest>("reserve", "预留离线额度");
        TypedAction<OfflineScanRequest>("sync", "补传离线投料");
        TypedAction<ReportRequest>("report", "生产报工");
        TypedAction<BatchRequest>("pack", "装箱");
        TypedAction<BatchRequest>("label", "贴标");
        TypedAction<BatchRequest>("release", "成品批次放行");
        TypedAction<ShipmentRequest>("ship", "批次出货");
        TypedAction<ReceiveRequest>("receive", "采购收货");
        TypedAction<SupplierReturnRequest>("supplierReturn", "供应商退货出库");
        TypedAction<ReplacementRequest>("replacement", "换货分批收货并冻结");
        TypedAction<StageWipRequest>("stageWip", "半成品入库待检");
        TypedAction<ReleaseWipRequest>("releaseWip", "核对半成品实物批号并放行");
        TypedAction<MoveRequest>("move", "整批移库");
        TypedAction<CountRequest>("count", "提交仓库盘点");
        TypedAction<ReviewRequest>("review", "盘点差异复核");
        TypedAction<TransferMaterialRequest>("issue", "领料出库");
        TypedAction<TransferMaterialRequest>("return", "线边余料退库");
        TypedAction<TransferMaterialRequest>("remainder", "开包余料退库");
        api.MapPost("/actions/{action}", Execute).RequireAuthorization();
    }
}
