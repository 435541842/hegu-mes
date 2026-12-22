namespace Hegu.MES.Domain;

using System.Globalization;
public sealed record Recipe(string[] Materials, Dictionary<string, decimal> Rates)
{
    public static Recipe Create(string materials, string rates)
    {
        var codes = materials.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
        if (codes.Length == 0) throw new Rule("配方含未建档编码");
        var map = new Dictionary<string, decimal>();
        if (rates != "")
        {
            var values = rates.Split(',');
            if (values.Length != codes.Length) throw new Rule("标准用量需和编码一一对应");
            for (int i = 0; i < codes.Length; i++)
            {
                if (!decimal.TryParse(values[i].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) || n <= 0)
                    throw new Rule("标准用量必须大于零");
                map[codes[i]] = n;
            }
        }
        return new Recipe(codes, map);
    }
}
