namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public static class ExportPolicy
{
    public static readonly IReadOnlySet<string> Kinds = new HashSet<string> { "操作流水", "生产工单", "报工记录", "库存明细", "质检记录", "客商档案", "出货记录" };
    public static DateOnly Day(JsonObject p, string k) => DateOnly.TryParseExact(p.Str(k), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and < 9999 ? d : throw new Rule("请选择有效日期");
    public static void Check(string kind, string format, JsonObject p, Staff user)
    {
        if (!Kinds.Contains(kind) || format is not ("xlsx" or "csv")) throw new Rule("不支持的导出类型");
        if (user.Role == "warehouse" && kind is not ("库存明细" or "出货记录" or "客商档案")) throw new Rule("当前岗位无导出权限", 403);
        if (kind is not ("库存明细" or "客商档案") && Day(p, "from") > Day(p, "to")) throw new Rule("开始日期不能晚于结束日期");
        if (p.Str("line") != "" && p.Str("line") != "0" && (kind is not ("报工记录" or "生产工单") || p.Int("line") > 15)) throw new Rule("产线无效");
    }
}
