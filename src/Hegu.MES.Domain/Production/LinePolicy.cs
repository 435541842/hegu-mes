namespace Hegu.MES.Domain;

public static class LinePolicy
{
    static void Require(bool ok, string msg) { if (!ok) throw new Rule(msg); }
    public static string[] Devices(string value)
    {
        var ids = new List<string>();
        foreach (var pair in value.Split('|'))
        {
            var parts = pair.Split('=', StringSplitOptions.TrimEntries);
            Require(parts.Length == 2 && parts[0] != "", "请按 工位=设备1,设备2|工位=设备3 填写");
            foreach (var d in parts[1].Split(',', StringSplitOptions.TrimEntries))
            {
                Require(d.Length is > 0 and <= 32 && !ids.Contains(d), "设备号为空、过长或重复");
                ids.Add(d);
            }
        }
        return ids.ToArray();
    }
}
