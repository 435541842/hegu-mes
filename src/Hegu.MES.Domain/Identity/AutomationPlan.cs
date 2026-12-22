namespace Hegu.MES.Domain;

using System.Globalization;

public sealed record FlowTest(string Field,string Op,string Value);
public sealed record FlowMatch(string Field,string Op,string Value,FlowTest[]? Extra=null,string Join="全部")
{
    IEnumerable<FlowTest> Tests() => new[]{new FlowTest(Field,Op,Value)}.Concat(Extra??[]);

    public void Validate(ExtensionForm form)
    {
        if(Join is not ("全部" or "任一") || Extra is {Length:>4})
            throw new Rule("每层可配置 1 至 5 条全部或任一成立的条件");
        foreach(var c in Tests())
        {
            var f=form.Fields.FirstOrDefault(x=>x.Key==c?.Field);
            if(c==null || f==null || !AutomationPlan.Clean(c.Value,100) ||
               c.Op is not ("等于" or "不等于" or "大于" or "小于") ||
               (c.Op is "大于" or "小于" && f.Kind!="数字")) throw new Rule("请核对字段、条件和比较值");
            ExtensionForm.CheckValue(f,c.Value,false);
        }
    }

    public bool Matches(ExtensionForm form,Dictionary<string,string> values)
    {
        bool Hit(FlowTest c)
        {
            if(!values.TryGetValue(c.Field,out var raw))return false;
            var cmp=form.Fields.Single(f=>f.Key==c.Field).Kind=="数字" ?
                decimal.Parse(raw,CultureInfo.InvariantCulture).CompareTo(decimal.Parse(c.Value,CultureInfo.InvariantCulture)):
                string.CompareOrdinal(raw,c.Value);
            return c.Op switch {"等于"=>cmp==0,"不等于"=>cmp!=0,"大于"=>cmp>0,_=>cmp<0};
        }
        return Join=="全部"?Tests().All(Hit):Tests().Any(Hit);
    }
}

public sealed record FlowFork(FlowMatch Condition,FlowPath Yes,FlowPath No);
public sealed record FlowStep(string Kind,string? Text=null,int Minutes=0,Guid? Report=null,int Revision=0);
public sealed record FlowPath(string? Approval,int Version,string? Amount,string[]? Show,FlowStep[] Steps,FlowFork? Fork=null);
public sealed record AutomationPlan(string Name,string Trigger,string? Form,int FormVersion,int Hour,
    FlowMatch? Condition, FlowPath Yes, FlowPath? No)
{
    public static bool Clean(string? text,int max)=>!string.IsNullOrWhiteSpace(text) && text.Trim()==text &&
        text.Length<=max && !text.Any(char.IsControl);

    public void Validate(ExtensionForm? form)
    {
        if(!Clean(Name,40) || Trigger is not ("表单" or "每日") || Hour is <0 or >23 || Yes==null)
            throw new Rule("请填写名称、触发方式及有效时间");
        if(Trigger=="每日")
        {
            if(!string.IsNullOrEmpty(Form) || FormVersion!=0 || Condition!=null || No!=null)
                throw new Rule("每日计划不能绑定单据或字段条件");
        }
        else
        {
            ExtensionForm.Code(Form);
            if(form==null || FormVersion<1)throw new Rule("请选择已发布的本厂表单");
            if((Condition==null)!=(No==null)) throw new Rule("请配置条件及两条分支");
            Condition?.Validate(form);
        }
        if(Condition==null && Yes.Fork!=null)throw new Rule("请先配置主条件");
        foreach(var path in Walk(Yes,1).Concat(No==null?[]:Walk(No,1)))
        {
            if(path.Fork is { } fork)
            {
                if(form==null || fork.Condition==null || fork.Yes==null || fork.No==null ||
                   path.Steps is not {Length:0} || !string.IsNullOrEmpty(path.Approval) || path.Version!=0 ||
                   path.Show is {Length:>0} || !string.IsNullOrEmpty(path.Amount))
                    throw new Rule("分流节点必须包含完整条件及两条分支，不能附加动作或审批");
                fork.Condition.Validate(form);
                continue;
            }
            if(!string.IsNullOrEmpty(path.Approval))
            {
                if(form==null || !ApprovalRoute.Kinds.Skip(3).Contains(path.Approval) || path.Version<1)
                    throw new Rule("表单仅可发起非记账类申请");
                if(!string.IsNullOrEmpty(path.Amount) && !form.Fields.Any(f=>f.Key==path.Amount && f.Kind=="数字" && f.Required))
                    throw new Rule("审批金额必须取自必填数字字段");
                if(path.Show is { } fields && (fields.Length>8 || fields.Distinct().Count()!=fields.Length ||
                    fields.Any(k=>!form.Fields.Any(f=>f.Key==k))))throw new Rule("审批摘要最多选择 8 个已定义字段");
            }
            else if(path.Show is {Length:>0} || !string.IsNullOrEmpty(path.Amount) || path.Version!=0)
                throw new Rule("未启用审批的分支不能携带审批配置");
            if(path.Steps is not {Length:>=1 and <=8})throw new Rule("每个分支请编排 1 至 8 个动作");
            foreach(var step in path.Steps)
            {
                if(step==null || step.Text?.Length>100 || step.Kind switch
                {
                    "通知"=>!Clean(step.Text,100),
                    "等待"=>step.Minutes is <1 or >43200,
                    "报表"=>step.Report==null || step.Report==Guid.Empty || step.Revision<1,
                    _=>true
                })throw new Rule("动作仅支持站内通知、1 至 43200 分钟等待或已保存报表");
            }
            if(path.Steps[^1].Kind=="等待")throw new Rule("等待后还需安排实际动作");
        }
    }

    static IEnumerable<FlowPath> Walk(FlowPath path,int depth)
    {
        if(depth>3) throw new Rule("最多支持三层条件分支");
        yield return path;
        if(path.Fork is not { } fork)yield break;
        foreach(var child in Walk(fork.Yes,depth+1)) yield return child;
        foreach(var child in Walk(fork.No,depth+1)) yield return child;
    }

    public IEnumerable<FlowPath> Paths()=>Walk(Yes,1).Concat(No==null?[]:Walk(No,1)).Where(p=>p.Fork==null);

    public bool Matches(ExtensionForm? form,Dictionary<string,string> values) =>
        Condition?.Matches(form!,values)??true;

    public string Route(ExtensionForm? form,Dictionary<string,string> values)
    {
        var route=Matches(form,values)?"Y":"N";
        var path=route=="Y"?Yes:No!;
        while(path.Fork is { } fork)
        {
            var hit=fork.Condition.Matches(form!,values);
            route+=hit?"Y":"N";
            path=hit?fork.Yes:fork.No;
        }
        return route;
    }

    public FlowPath Resolve(string route)
    {
        var path=route[0]=='Y'?Yes:No!;
        foreach(var turn in route.Skip(1)) path=turn=='Y'?path.Fork!.Yes:path.Fork!.No;
        return path;
    }

    public static decimal AmountOf(FlowPath path,Dictionary<string,string> values)
    {
        if(string.IsNullOrEmpty(path.Amount))return 0;
        if(!values.TryGetValue(path.Amount,out var raw) || !decimal.TryParse(raw,NumberStyles.AllowLeadingSign |
           NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n) || n<0 || n>99999999999999m ||
           decimal.Round(n,2)!=n)throw new Rule("审批金额必须非负且最多两位小数");
        return n;
    }

    public static DateTimeOffset Next(int hour,DateTimeOffset now)
    {
        var local=now.ToOffset(TimeSpan.FromHours(8));
        var at=new DateTimeOffset(local.Date.AddHours(hour),local.Offset);
        return (at<=local ? at.AddDays(1):at).ToUniversalTime();
    }
}

