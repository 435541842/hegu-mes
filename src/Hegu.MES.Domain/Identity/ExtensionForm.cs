namespace Hegu.MES.Domain;

using System.Globalization;
using System.Text.RegularExpressions;

public sealed record FormField(string Key, string Label, string Kind, bool Required=false,
    decimal? Min=null, decimal? Max=null, string[]? Options=null, bool Wide=false);

public sealed record FormCondition(string Field, string Op, string Value, string Effect, string? Target, string Message);

public sealed record ExtensionForm(string Title, string Menu, string Section, int Sort, int Columns,
    string Prefix, string Cycle, int Digits, string Link, string[] Roles, bool Share,
    FormField[] Fields, FormCondition[] Rules,BusinessPage? Page=null)
{
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    static bool Text(string? s,int max) => !string.IsNullOrWhiteSpace(s) && s.Length<=max &&
        s.Trim()==s && !s.Any(char.IsControl);
    public static void Code(string? code)
    {
        if (!Text(code,24) || !Regex.IsMatch(code!, @"\A[A-Z][A-Z0-9_]*\z"))
            throw new Rule("表单编码须为大写字母开头的字母、数字或下划线，最多 24 位");
    }

    public void Validate()
    {
        if (!Text(Title,40) || !Text(Menu,20) || !Text(Section,16) || Sort is <0 or >999 ||
            Columns is <1 or >3 || Link is not ("无" or "工单" or "原料批号" or "成品批号"))
            throw new Rule("请核对标题、菜单、分组、排序、列数及关联业务");
        if (!Text(Prefix,12) || !Regex.IsMatch(Prefix,@"\A[A-Z][A-Z0-9]*\z") ||
            Cycle is not ("每日" or "每月" or "连续") || Digits is <3 or >9)
            throw new Rule("前缀为大写字母开头的 1 至 12 位字母数字，流水位数为 3 至 9");
        var templates=AccessPolicy.Rules.Single(r=>r.Code=="formSubmit").Roles;
        if (Roles==null || Roles.Length>templates.Length+1 ||
            Roles.Any(r=>r!="viewer" && !templates.Contains(r)) || Roles.Distinct().Count()!=Roles.Length)
            throw new Rule("授权岗位无效");
        if (Fields is not {Length:>=1 and <=40} || Rules is not {Length:<=24})
            throw new Rule("可配置 1 至 40 个字段，最多 24 条规则");
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var labels=new HashSet<string>();
        foreach (var f in Fields)
        {
            if (f==null || !Text(f.Key,30) || !Regex.IsMatch(f.Key,@"\A[a-zA-Z][a-zA-Z0-9_]*\z") ||
                f.Key is "constructor" or "prototype" || !keys.Add(f.Key) || !Text(f.Label,30) || !labels.Add(f.Label))
                throw new Rule("字段编码应为字母开头，字段编码和名称各自不可重复");
            if (f.Kind is not ("文本" or "数字" or "日期" or "单选" or "多行"))
                throw new Rule("不支持的字段类型");
            if (f.Kind=="单选" && (f.Options is not {Length:>=2 and <=30} ||
                f.Options.Any(x=>!Text(x,40)) || f.Options.Distinct().Count()!=f.Options.Length))
                throw new Rule(f.Label+" 请设置 2 至 30 个不同选项");
            if (f.Kind!="单选" && f.Options is {Length:>0} ||
                f.Kind!="数字" && (f.Min!=null || f.Max!=null) || f.Min>f.Max)
                throw new Rule(f.Label+" 字段范围或选项设置错误");
        }
        Page?.Validate(this);
        foreach (var r in Rules)
        {
            var f=Fields.FirstOrDefault(x=>x.Key==r?.Field);
            if (r==null || f==null || !Text(r.Value,100) || !Text(r.Message,100) ||
                r.Op is not ("等于" or "不等于" or "大于" or "小于") ||
                (r.Op is "大于" or "小于" && f.Kind!="数字") ||
                r.Effect is not ("阻止" or "必填") ||
                (r.Effect=="必填" && (r.Target==r.Field || !Fields.Any(x=>x.Key==r.Target))))
                throw new Rule("请核对规则条件、目标字段和提示语");
            CheckValue(f,r.Value,false);
        }
    }

    static decimal Number(string s) => decimal.Parse(s,Invariant);
    internal static void CheckValue(FormField f,string s,bool bounds)
    {
        if (s.Length>(f.Kind=="多行"?1000:200) || s.Any(c=>char.IsControl(c) &&
            !(f.Kind=="多行" && c is '\n' or '\r'))) throw new Rule(f.Label+" 过长或包含无效字符");
        if (f.Kind=="数字")
        {
            if (!Regex.IsMatch(s,@"\A-?[0-9]{1,15}(\.[0-9]{1,6})?\z"))
                throw new Rule(f.Label+" 请输入数字，整数最多 15 位，小数最多 6 位");
            var n=Number(s);
            if (bounds && (n<f.Min || n>f.Max)) throw new Rule(f.Label+" 超出允许范围");
        }
        if (f.Kind=="日期" && !DateOnly.TryParseExact(s,"yyyy-MM-dd",Invariant,DateTimeStyles.None,out _))
            throw new Rule(f.Label+" 日期无效");
        if (f.Kind=="单选" && !f.Options!.Contains(s)) throw new Rule(f.Label+" 选项无效");
    }

    public Dictionary<string,string> Evaluate(Dictionary<string,string>? values)
    {
        if (values==null || values.Count>Fields.Length || values.Keys.Any(k=>!Fields.Any(f=>f.Key==k)))
            throw new Rule("提交中包含未定义的字段");
        var clean=new Dictionary<string,string>();
        foreach(var f in Fields)
        {
            var s=values.GetValueOrDefault(f.Key)?.Trim()??"";
            if (s.Length==0)
            {
                if (f.Required) throw new Rule("请填写"+f.Label);
                continue;
            }
            CheckValue(f,s,true);
            clean.Add(f.Key,s);
        }
        if (clean.Count==0) throw new Rule("请至少填写一个字段");
        foreach(var r in Rules)
        {
            if (!clean.TryGetValue(r.Field,out var v)) continue;
            var cmp=Fields.Single(f=>f.Key==r.Field).Kind=="数字" ?
                Number(v).CompareTo(Number(r.Value)) : string.CompareOrdinal(v,r.Value);
            var hit=r.Op switch {"等于"=>cmp==0,"不等于"=>cmp!=0,"大于"=>cmp>0,_=>cmp<0};
            if (hit && (r.Effect=="阻止" || !clean.ContainsKey(r.Target!))) throw new Rule(r.Message);
        }
        return clean;
    }

    public bool AllowsWrite(string[] grants) =>
        (Page?.Writers??Roles).Intersect(grants).Any(x=>x!="viewer");

    public string Period(DateTimeOffset time) => Cycle=="连续" ? "" :
        time.ToOffset(TimeSpan.FromHours(8)).ToString(Cycle=="每日"?"yyyyMMdd":"yyyyMM",Invariant);

    public string Serial(string period,long n) =>
        Prefix+"-"+(period==""?"":period+"-")+n.ToString("D"+Digits,Invariant);
}

