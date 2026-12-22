namespace Hegu.MES.Domain;

using System.Text;
using System.Text.RegularExpressions;

public sealed record MasterRecord(string Kind,string Code,string Name,string Category,string Local="",int Version=0,
    string Redirect="",int TargetVersion=0)
{
    public static readonly string[] Kinds=["物料","产品","客户","供应商"];
    static string Clean(string? input,int max)
    {
        if(string.IsNullOrWhiteSpace(input) || input.Length>300 || input.Any(char.IsControl))
            throw new Rule("请填写有效的类别、编码、名称及分类");
        var text=Regex.Replace(input.Normalize(NormalizationForm.FormKC).Trim(),@"\s+"," ");
        if(text.Length>max || text.Length==0 || "=+-@".Contains(text[0]))throw new Rule("字段过长或以公式符号开头");
        return text;
    }
    static string Key(string s)
    {
        var code=Clean(s,32).ToUpperInvariant();
        if(!Regex.IsMatch(code,"^[A-Z][A-Z0-9_.-]*$"))throw new Rule("主编码须为字母开头，最多 32 位字母、数字、点、横杠或下划线");
        return code;
    }
    public MasterRecord Standard()
    {
        var kind=Clean(Kind,8);
        var code=Key(Code);
        var target=string.IsNullOrWhiteSpace(Redirect)?"":Key(Redirect);
        if(!Kinds.Contains(kind) || Version<0 || Local==null || Local.Length>160 || Local.Any(char.IsControl))
            throw new Rule("类别、来源标识或版本无效");
        if(target==code || (target=="" ? TargetVersion!=0 : Version<1 || TargetVersion<1))
            throw new Rule("合并需要两个不同且已发布的版本");
        // Source keys must round trip exactly; customer and supplier keys can include spaces.
        return new(kind,code,Clean(Name,100),Clean(Category,60),Local,Version,target,TargetVersion);
    }

    public static MasterRecord[] Batch(MasterRecord[]? input)
    {
        if(input is not {Length:>=1 and <=500})throw new Rule("每批接受 1 至 500 行");
        var keys=new HashSet<(string,string)>();
        var links=new HashSet<(string,string)>();
        var rows=new List<MasterRecord>();
        foreach(var row in input)
        {
            try
            {
                var r=row?.Standard()??throw new Rule("缺少内容");
                if(!keys.Add((r.Kind,r.Code)))throw new Rule("批内主编码重复");
                if(r.Local!="" && !links.Add((r.Kind,r.Local)))throw new Rule("批内重复关联本厂档案");
                if(r.Redirect!="" && input.Length!=1)throw new Rule("合并须独立审批");
                rows.Add(r);
            }
            catch(Rule ex){throw new Rule($"第 {rows.Count+1} 条 · {ex.Message}");}
        }
        return rows.ToArray();
    }
}

