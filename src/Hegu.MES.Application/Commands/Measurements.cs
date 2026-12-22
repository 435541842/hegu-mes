namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
static class Measurements
{
    public static decimal? Weight(JsonObject p, string key, bool allowZero = false) =>
        p.Str(key) == "" ? null : WarehousePolicy.DecimalValue(p.Str(key), allowZero ? 3 : 6, allowZero);

}
