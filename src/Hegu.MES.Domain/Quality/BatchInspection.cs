namespace Hegu.MES.Domain;

public sealed record OpenIssue(string Id, string Batch, string Kind, bool Remedied);
public sealed record PatrolReading(bool Metal, bool Seal, bool WeightOk, decimal Grams)
{
    public bool Passes => InspectionResult.InProcess(Metal, Seal, WeightOk, Grams);
}

public sealed record InspectionDecision(string Kind, string Previous, bool Passed, string Description,
    PatrolReading? Reading)
{
    public bool BlockReservations => !Passed;
}

public sealed class BatchInspection(string batch, string state)
{
    public static IEnumerable<string> RequiredEvidence(string action, bool outstanding)
    {
        if (outstanding) throw new Rule("批次有未关闭的质检异常，请先完成整改和复验");
        foreach (var kind in IndustryCatalog.Production.PhotoChecks)
            if (kind=="清场" || action is "pack" or "label" or "release" or "ship") yield return kind;
    }

    private void EnsureEditable()
    {
        if (state is not ("生产中" or "已结批" or "待放行")) throw new Rule("当前状态不可登记");
    }

    public string Remedy(OpenIssue? issue, string id, string measure)
    {
        EnsureEditable();
        if (issue == null || issue.Batch != batch || issue.Id != id || issue.Remedied)
            throw new Rule("该异常不属于本批次或已处置", 409);
        if (string.IsNullOrWhiteSpace(measure)) throw new Rule("请填写整改措施");
        return issue.Kind + "整改 · " + measure;
    }

    public InspectionDecision Decide(OpenIssue? issue, string kind, string previous, bool? passed,
        PatrolReading? reading, string note, bool photo)
    {
        EnsureEditable();
        if (!IndustryCatalog.Production.Checks.Contains(kind)) throw new Rule("检查类型无效");
        if (previous != "")
        {
            if (issue == null || !issue.Remedied || issue.Batch != batch || issue.Kind != kind || previous != issue.Id)
                throw new Rule("请选择同批次、同项目且完成整改的待复验记录", 409);
        }
        else if (issue != null) throw new Rule("本项目已有异常，请通过原记录整改、复验");

        var ok = (kind == "巡检" ? reading?.Passes : passed) ?? throw new Rule("请明确选择各项检查结果");
        new InspectionResult(ok, note).Check(kind, photo);
        var description = kind + (previous != "" ? "复验" : "") + " · " + (ok ? "合格" : "异常") + " " + note;
        return new(kind, previous, ok, description, kind == "巡检" ? reading : null);
    }
}
