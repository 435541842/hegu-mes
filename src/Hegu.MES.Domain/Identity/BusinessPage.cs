namespace Hegu.MES.Domain;

public sealed record PageGroup(string Name,string[] Keys);
public sealed record FieldCopy(string From,string To);
public sealed record ObjectSource(string Code,int Version,FieldCopy[] Copies);
public sealed record BusinessPage(string Style,string[] Columns,PageGroup[] Groups,string[] Writers,ObjectSource? Source=null)
{
    public void Validate(ExtensionForm form)
    {
        bool ValidKeys(string[] keys)=>keys.Distinct().Count()==keys.Length &&
            keys.All(key=>form.Fields.Any(f=>f.Key==key));
        if(Style is not ("表格" or "卡片") || Columns is not {Length:>=1 and <=8} || !ValidKeys(Columns))
            throw new Rule("请选择列表样式及 1 至 8 个不同的列表字段");
        if(Groups is not {Length:>=1 and <=8} ||
            Groups.Any(g=>g==null || !AutomationPlan.Clean(g.Name,20) || g.Keys is not {Length:>=1 and <=40}) ||
            Groups.Select(g=>g.Name).Distinct().Count()!=Groups.Length ||
            !ValidKeys(Groups.SelectMany(g=>g.Keys).ToArray()))
            throw new Rule("请设置 1 至 8 个不同的详情分组，每组至少包含一个字段，字段不能重复");
        if(Writers==null || Writers.Distinct().Count()!=Writers.Length ||
            Writers.Any(r=>r=="viewer" || !form.Roles.Contains(r)))
            throw new Rule("录入岗位必须是已授权的非只读岗位");
        if(Source is not { } source)return;
        ExtensionForm.Code(source.Code);
        if(form.Link!="无" || source.Version<1 || source.Copies is not {Length:<=8} ||
            source.Copies.Any(m=>m==null || !AutomationPlan.Clean(m.From,30)) ||
            !ValidKeys(source.Copies.Select(m=>m.To).ToArray()))
            throw new Rule("对象关联不能与内置业务关联同时使用，最多映射 8 个不同的目标字段");
    }

    public void CheckSource(string code,ExtensionForm target,ExtensionForm parent)
    {
        if(Source is not { } source)return;
        if(code==source.Code)throw new Rule("不能关联自身");
        foreach(var m in source.Copies)
        {
            var from=parent.Fields.FirstOrDefault(f=>f.Key==m.From);
            var to=target.Fields.Single(f=>f.Key==m.To);
            if(from==null || from.Kind!=to.Kind || (to.Required && !from.Required) ||
               (to.Kind=="单选" && from.Options!.Except(to.Options!).Any()))
                throw new Rule("请核对来源字段类型、必填标记及可用选项");
        }
    }

    public void Copy(Dictionary<string,string> values,Dictionary<string,string> parent)
    {
        foreach(var m in Source!.Copies)
        {
            var expected=parent.GetValueOrDefault(m.From,"");
            if(values.TryGetValue(m.To,out var input) && input!=expected)
                throw new Rule("联动字段已变化，请重新选择来源单据",409);
            values[m.To]=expected;
        }
    }
}

