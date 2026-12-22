namespace Hegu.MES.Domain;

public record LaunchEntry(string Item,string Decision,string Actor,bool Fresh,string Owner="",bool Assigned=false);

public static class LaunchReview
{
    public static readonly string[] Items = [
        "岗位授权与厂内外隔离","扫码离线与紧急冻结","标签打印与备用设备",
        "到货检验与批次追溯","审批付款与 ERP 对账","主备切换与独立恢复",
        "停复产与安灯协同","设备维修与预防维护","作业指导与电子批档",
        "试点硬件与现场联调","期初库存与主数据核对","切换值守与回退演练",
        "整班负载与稳定性","历史迁移与财务对账","全厂设备铺设与培训"
    ];
    public const string Scope="试点产线", Pilot="单线试点", Full="整体验收", Result="试点运行复盘";
    public static readonly string[] Deferrable=[
        "审批付款与 ERP 对账","设备维修与预防维护","整班负载与稳定性","历史迁移与财务对账","全厂设备铺设与培训"
    ];
    public static bool Complete(LaunchEntry[] entries) =>
        Items.All(key=>entries.Any(e=>e.Item==key && e.Decision=="通过" && e.Fresh));

    public static string[] Missing(LaunchEntry[] entries) => Items.Where(key=>
        !entries.Any(e=>e.Item==key && (e.Decision=="通过" ? e.Fresh :
            Deferrable.Contains(key) && e.Assigned && e.Decision is "整改" or "提交复验" or "复验退回"))).ToArray();

    // The caller supplies the latest event per item since this line was selected.
    public static void Check(string item,string decision,string actor,LaunchEntry[] entries,bool signed,bool blocked,bool pilot=false)
    {
        if(decision=="撤回" && item=="整体验收" && signed)return;
        if(signed)throw new Rule("须先撤回本次签核",409);
        if(item==Pilot && decision=="撤回" && pilot)return;
        if(item==Scope && decision=="通过")
        {
            if(pilot || entries.Any(e=>e.Decision is "整改" or "提交复验" or "复验退回"))
                throw new Rule("请先撤回签核并办结未结整改",409);
            return;
        }
        if(item==Result)
        {
            if(!pilot || decision!="通过")throw new Rule("请在试点签核后登记运行复盘",409);
            return;
        }
        if(Items.Contains(item))
        {
            var last=entries.FirstOrDefault(e=>e.Item==item);
            if(last?.Decision=="提交复验")
            {
                if(decision is not ("通过" or "复验退回"))throw new Rule("待复验项目请先完成复验",409);
                if(last.Actor==actor)throw new Rule("整改提交人不能自行复验",403);
                return;
            }
            if(decision=="整改")return;
            if(last?.Decision is "整改" or "复验退回")
            {
                if(decision!="提交复验")throw new Rule("请由整改责任人提交复验",409);
                if(last.Owner!=actor)throw new Rule("请由指定责任人提交复验",403);
                return;
            }
            if(decision=="通过")return;
            throw new Rule("当前项目无对应的整改任务",409);
        }
        if(decision!="签核" || item is not (Full or Pilot))throw new Rule("验收项目或动作不正确");
        if(item==Pilot && (pilot || Missing(entries).Length!=0))
            throw new Rule("试点已签核或验收项缺失、过期、整改责任或期限无效",409);
        if(item==Full && (!pilot || !Complete(entries) ||
            !entries.Any(e=>e.Item==Result && e.Decision=="通过" && e.Fresh)))
            throw new Rule("须先完成单线试点、运行复盘及全部验收整改，过期项需重新核对",409);
        if(entries.Any(e=>e.Decision!="通过" && e.Owner==actor))
            throw new Rule("未结整改的责任人不能签核试点",403);
        if(entries.Any(e=>(Items.Contains(e.Item) || e.Item==Result) && e.Actor==actor))
            throw new Rule("请由未登记本轮验收项的另一位管理员签核",403);
        if(blocked)throw new Rule("仍有上线阻断项，请重新检查",409);
    }
}
