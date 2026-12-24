namespace Hegu.MES.Domain;

// Guidance for the shift review only. It never grants or revokes production access.
public sealed record RolloutReview(int Active, int Critical, int Pending, int Reopened, int Repeated, int MissingResponse)
{
    public string Advice => this switch
    {
        { Critical: >0 } => "优先核对严重风险，联系现场确认隔离和停线需要",
        { Active: >0 } => "跟进未恢复信号，核实责任人及现场进度",
        { Reopened: >0 } => "追查结案后复发，复核前次措施与现场证据",
        { Repeated: >0 } => "核对同单反复触发原因，补充防复发措施",
        { Pending: >0 } => "信号已恢复，补全处理证据并安排独立复核",
        { MissingResponse: >0 } => "核查没有人工响应记录的轮次和交接情况",
        _ => "继续观察，交班时核对处理记录"
    };
}
