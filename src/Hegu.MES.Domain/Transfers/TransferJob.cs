namespace Hegu.MES.Domain;

// A command addresses one particular execution. A retry must never adopt a later one.
public sealed record TransferJob(string Kind, string Stage, string Status, int Attempt, string ActorVersion)
{
    public const string Import = "业务导入";

    public static void DemandAccess(string role, bool onsite, bool importing)
    {
        if (role is not ("admin" or "leader" or "viewer" or "qc" or "warehouse" or "custom") ||
            importing && (!onsite || role is not ("admin" or "custom")))
            throw new Rule("没有此任务权限", 403);
    }

    public TransferChange Decide(string operation, string stage, int? attempt, string? note, string actorVersion)
    {
        if (operation != "取消" && ActorVersion != actorVersion)
            throw new Rule("账号授权已变更，请取消旧任务并重新提交", 409);
        if (Stage != stage || Attempt != attempt)
            throw Changed();

        return (operation, Status) switch
        {
            ("确认", "待确认") when Kind == Import && Stage == "预检" =>
                new("入账", "排队中", RequireNote(note), true),
            ("重试", "失败") => new(Stage, "排队中", null, true),
            ("取消", "排队中" or "待确认" or "处理中") => new(Stage, "已取消", null, false),
            _ => throw Changed()
        };
    }

    public TransferOutcome Complete(int errors)
    {
        if (Status != "处理中" || errors < 0 ||
            (Kind == Import ? Stage is not ("预检" or "入账") : Stage != "导出"))
            throw Changed();
        if (errors > 0) return new("有错误", "整表未入账，请下载错误清单", false);
        if (Stage == "预检") return new("待确认", "尚未入账，请核对工作簿和行数", false);
        return new("已完成", "", Stage == "入账");
    }

    static string RequireNote(string? note) =>
        !string.IsNullOrWhiteSpace(note) && note.Length <= 200 ? note.Trim() : throw new Rule("请填写 200 字以内的确认说明");

    public static Rule Changed() => new("任务状态已变化，请刷新", 409);
}

public sealed record TransferChange(string Stage, string Status, string? Note, bool ResetProgress);
public sealed record TransferOutcome(string Status, string Message, bool PostImport);
