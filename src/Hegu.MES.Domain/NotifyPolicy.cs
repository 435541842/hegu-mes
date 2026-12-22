namespace Hegu.MES.Domain;

public static class NotifyPolicy
{
    public static readonly string[] Fields = ["工厂","级别","标题","单号","状态","动作","阶段","时间"];
    public static void Validate(string template, int[] minutes)
    {
        if (string.IsNullOrWhiteSpace(template) || template.Length > 240 || template.Any(char.IsControl)
            || !template.Contains("{单号}") || !template.Contains("{标题}"))
            throw new Rule("模板须包含 {单号} 与 {标题}，限 240 个单行字符");
        var rest = Fields.Aggregate(template, (s, name) => s.Replace("{" + name + "}", " "));
        if (rest.Contains('{') || rest.Contains('}')) throw new Rule("存在未知的模板字段");
        if (minutes.Length is < 1 or > 3 || minutes[0] != 0 ||
            minutes.Skip(1).Where((n,i) => n <= minutes[i] || n > 1440).Any())
            throw new Rule("首发为 0 分钟，最多两级升级，时限须递增且不超过 1440 分钟");
    }

    public static string Stage(int stage) => stage switch { 0 => "首发", 1 => "一级升级", _ => "二级升级" };
    public static int RetrySeconds(int attempt) => attempt switch { 1 => 30, 2 => 120, _ => 0 };
}
