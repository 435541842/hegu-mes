namespace Hegu.MES.Domain;

public sealed record IndustryChange(int Revision,string Action,string Actor)
{
    public bool Pending => Action is "保存" or "恢复";

    public void Validate(string actor,string action,int revision,int source)
    {
        if(Revision!=revision)throw new Rule("行业配置已变更，请刷新后核对",409);
        if(action=="恢复")
        {
            if(source<0 || source>revision)throw new Rule("请指定有效的历史发布版本");
        }
        else if(source!=0)throw new Rule("只有恢复操作可以指定历史版本");
        if(action is "发布" or "退回" or "撤销")
        {
            if(!Pending)throw new Rule("没有待复核的行业方案",409);
            if(action=="撤销" && Actor!=actor)throw new Rule("仅提交人可撤销方案",403);
            if(action!="撤销" && Actor==actor)throw new Rule("请由另一名管理员复核",403);
        }
        else if(action is "保存" or "恢复")
        {
            if(Pending)throw new Rule("请先处理待复核方案",409);
        }
        else throw new Rule("不支持的行业操作");
    }
}
