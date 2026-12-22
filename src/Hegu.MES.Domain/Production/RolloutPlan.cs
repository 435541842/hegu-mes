namespace Hegu.MES.Domain;

public sealed record RolloutLine(int Line,int Wave,long Admission,string Status,string Planner,
    string Approver="",string Operator="",Guid Opening=default,string Reviewer="",string Batch="",bool Returning=false,string ResumedBy="")
{
    public bool Enabled => Status is "观察中" or "已验收";
    public bool Pending => Status is "待审批" or "待放线" or "观察中" or "观察暂停";
}

public sealed record RolloutPlan(int Number,RolloutLine[] Rows)
{
    public const string Item="灰度投产";
    public static RolloutPlan Empty => new(0,[]);
    public static string Decision(string action) => action switch
    {
        "建批" or "放线" => "通过",
        "审批" or "验收" or "恢复" => "签核",
        "回退" or "整批回退" => "撤回",
        _ => throw new Rule("未知灰度投产操作")
    };

    // Derive pauses even if no one has opened the board since the shift changed.
    public RolloutPlan AtCredential(long current) => new(Number,Rows.Select(row=>
        row.Status=="观察中" && (current<=0 || row.Admission!=current)
            ? row with {Status="观察暂停"} : row).ToArray());

    public RolloutPlan Advance(string action,int wave,int[] lines,int pilot,string actor,
        long admission,Guid operation,string batch="")
    {
        _=Decision(action);
        if (pilot<=0 || lines.Length==0 || lines.Any(n=>n<=0 || n==pilot) ||
            lines.Distinct().Count()!=lines.Length)
            throw new Rule("请选择不重复的非试点产线");
        if (action is "建批" or "审批" or "放线" or "恢复" or "验收" && admission<=0)
            throw new Rule("须先取得当前有效的扩线批准",409);
        if (action=="建批")
        {
            if (wave!=0) throw new Rule("批号由系统分配");
            if (Rows.Any(r=>r.Pending)) throw new Rule("上一批须先逐线验收或回退",409);
            if (Rows.Any(r=>lines.Contains(r.Line) && r.Enabled))
                throw new Rule("已启用的产线不能重复申请",409);
            var keep=Rows.Where(r=>!lines.Contains(r.Line));
            var added=lines.Select(line=>new RolloutLine(line,Number+1,admission,"待审批",actor,
                Returning:Rows.Any(r=>r.Line==line && (r.Returning || r.Opening!=Guid.Empty))));
            return new(Number+1,keep.Concat(added).OrderBy(r=>r.Line).ToArray());
        }
        var group=Rows.Where(r=>r.Wave==wave && r.Status!="已回退").ToArray();
        if (group.Length==0 || lines.Any(line=>group.All(r=>r.Line!=line)))
            throw new Rule("批次或产线状态已经变化",409);
        if (action is "审批" or "整批回退")
        {
            if (group.Length!=lines.Length) throw new Rule("请核对本批全部未回退产线",409);
        }
        else if (lines.Length!=1) throw new Rule("该操作仅能指定一条产线");

        RolloutLine Change(RolloutLine row)
        {
            if (row.Wave!=wave || !lines.Contains(row.Line)) return row;
            if (action is "审批" or "放线" or "验收" && row.Admission!=admission)
                throw new Rule("扩线批准已更换，请回退未启用产线后重新建批",409);
            if (action=="审批" && row.Planner==actor)
                throw new Rule("请由建批人以外的管理员审批",403);
            if (action=="恢复" && (row.Operator==actor || row.Admission==admission))
                throw new Rule("须更新扩线批准并由放线人以外的管理员复核恢复",403);
            if (action=="验收" && row.Operator==actor)
                throw new Rule("放线人不得自行验收",403);
            return action switch
            {
                "审批" when row.Status=="待审批" => row with {Status="待放线",Approver=actor},
                "放线" when row.Status=="待放线" => row with {Status="观察中",Operator=actor,Opening=operation},
                "恢复" when row.Status=="观察暂停" => row with {Status="观察中",Admission=admission,ResumedBy=actor},
                "验收" when row.Status=="观察中" => row with {Status="已验收",Reviewer=actor,Batch=batch},
                "回退" or "整批回退" => row with {Status="已回退"},
                _ => throw new Rule("当前产线状态不支持此操作",409)
            };
        }
        return new(Number,Rows.Select(Change).ToArray());
    }
}
