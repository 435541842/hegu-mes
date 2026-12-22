namespace Hegu.MES.Domain;

using System.Globalization;
public static class WarehousePolicy
{
    public static decimal DecimalValue(string text, int digits, bool allowZero)
    {
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
            || n < 0 || (!allowZero && n == 0) || n > 10000000 || n != decimal.Round(n, digits))
            throw new Rule($"数值应为{(allowZero ? "非负数" : "正数")}，最多 {digits} 位小数");
        return n;
    }

    public static string Zone(string zone, string kind)
    {
        if (zone is "" or "自动分库") zone = kind == "包材" ? "包材库" : "原料库";
        if (kind == "包材" ? zone != "包材库" : zone is not ("原料库" or "冷库"))
            throw new Rule("包材限存包材库，其余物料请选择原料库或冷库");
        return zone;
    }

}
