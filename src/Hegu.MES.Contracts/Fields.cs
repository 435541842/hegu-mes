namespace Hegu.MES.Contracts;

using System.Text.Json.Nodes;
public static class Fields
{
    public static string Str(this JsonObject o, string k) => o[k]?.ToString().Trim() ?? "";
    public static string Need(this JsonObject o, string k)
    {
        var s = o.Str(k); if (s.Length == 0 || s.Length > 200) throw new Rule("请检查必填项 " + k); return s;
    }
    public static decimal Num(this JsonObject o, string k) => decimal.TryParse(o.Str(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
    public static int Int(this JsonObject o, string k)
    {
        var v = o.Num(k); if (v < 1 || v > 10000000 || v != Math.Floor(v)) throw new Rule("请输入有效正整数 " + k); return (int)v;
    }
    public static bool Flag(this JsonObject o, string k) => o.Str(k).Equals("true", StringComparison.OrdinalIgnoreCase);
}
