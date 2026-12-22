namespace Hegu.MES.Domain;

public static class PdaPolicy
{
    public static bool AcceptVersion(int current,int minimum) => minimum>0 && current>=minimum;
    public static void Manage(string action,string code,string name,int minimum,int revision,string reason)
    {
        if(!GroupWorkflow.Code(code) || reason.Length is <2 or >160)
            throw new Rule("请核对设备编号与操作原因");
        if(action is not ("issue" or "disable" or "minimum" or "renew") ||
           (action=="issue" ? revision!=0 || name.Length is <1 or >50 : revision<1))
            throw new Rule("请核对终端名称、版本与操作");
        if(action is "minimum" or "issue" && minimum is <1 or >99999999)
            throw new Rule("最低版本号应为 1 至 99999999 的整数");
    }
}
