namespace Hegu.MES.Domain;

public record ApprovalNode(string Name,string Mode,int Minutes,string[] People);
public record ApprovalBranch(decimal Minimum,ApprovalNode[] Steps,string Zone="");
public static class ApprovalRoute
{
    public static readonly string[] Kinds=["采购","付款","退款","费用申请","请假申请","维修申请","内部申请"];
    public static void Validate(ApprovalBranch[]? routes)
    {
        if(routes is not { Length:>=1 and <=8 })throw new Rule("请配置 1 至 8 条金额分支");
        var seen=new HashSet<(string,decimal)>();
        foreach(var route in routes){
            if(route==null || route.Zone is not ("" or "冷库" or "原料库" or "包材库") ||
               !seen.Add((route.Zone,route.Minimum)) || route.Minimum<0 ||
               route==routes[0] && (route.Minimum!=0 || route.Zone!="") ||
               route.Minimum>99999999999999m || decimal.Round(route.Minimum,2)!=route.Minimum)
                throw new Rule("首档须为全部仓区 0 元起。同一仓区的起点不可重复，最多两位小数");
            if(route.Steps is not {Length:>=1 and <=8})throw new Rule("每条分支需要 1 至 8 个审批节点");
            var used=new HashSet<string>();
            foreach(var n in route.Steps){
                if(n==null || string.IsNullOrWhiteSpace(n.Name) || n.Name.Length>36 || n.Name.Any(char.IsControl)
                  || n.Minutes is <1 or >43200 || n.Mode is not ("会签" or "或签") || n.People is not {Length:>=1 and <=12})
                    throw new Rule("请检查节点名称、签核方式、人员及 1 至 43200 分钟的时限");
                if(n.People.Any(p=>string.IsNullOrWhiteSpace(p) || p.Length>80 || !used.Add(p)))
                    throw new Rule("同一审批路径中每人只能占一个审批席位");
            }
        }
    }
    public static ApprovalBranch Choose(ApprovalBranch[] routes,decimal amount,string requester,string zone="")
    {
        if(amount<0)throw new Rule("金额不能为负");
        var branch=routes.Where(r=>r.Minimum<=amount && (r.Zone=="" || r.Zone==zone))
            .OrderByDescending(r=>r.Minimum).ThenByDescending(r=>r.Zone!="").First();
        if(branch.Steps.Any(n=>n.People.Contains(requester)))
            throw new Rule("申请人与审批人冲突，请联系管理员调整流程，不允许自审",403);
        return branch;
    }
    public static string Vote(string mode,bool agree,int remaining,bool last)
    {
        if(!agree)return "已驳回";
        if(mode=="会签" && remaining>0)return "待会签";
        return last?"已批准":"下一节点";
    }
}
