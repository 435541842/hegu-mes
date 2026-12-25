namespace Hegu.MES.Domain;

public sealed record IntermediateOutput(string Material, string Unit, int UnitsPerCase)
{
    public decimal CaseWeight(decimal unitKg, bool circular)
    {
        if (circular) throw new Rule("半成品配方不能直接或间接使用自身产出");
        if (UnitsPerCase is < 1 or > 10000000 || unitKg <= 0 || unitKg * UnitsPerCase > 10000000)
            throw new Rule("请先维护半成品单位净重，并核对每箱包装数");
        return unitKg * UnitsPerCase;
    }

    public decimal Packages(decimal cases)
    {
        var count = cases * UnitsPerCase;
        if (cases <= 0 || cases != decimal.Truncate(cases) || count is <= 0 or > 10000000)
            throw new Rule("半成品产出数量超出范围，请核对报工和包装数");
        return count;
    }

    public void Release(string state, string scanned, string expected, bool expired, int checks, decimal expectedQty, LotBalance balance)
    {
        if (state != "待放行" || !balance.Frozen) throw new Rule("半成品未入库或已放行", 409);
        if (scanned != expected || balance.Lot != expected) throw new Rule("实物标签与该生产批次不一致");
        if (expired) throw new Rule("暂存半成品已过期，禁止放行");
        if (checks != IndustryCatalog.Production.IntermediateChecks.Length) throw new Rule("半成品清场、巡检或终检缺项");
        if (balance.Issues.Length != 0 || balance.Received != expectedQty || balance.Warehouse != expectedQty)
            throw new Rule("半成品数量与报工不符或有未核清差异");
    }
}
