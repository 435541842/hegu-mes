namespace Hegu.MES.Domain;

using System.Text.RegularExpressions;
public static class AccountPolicy
{
    public static void CheckLogin(string login, string current, bool reserved)
    {
        if (!Regex.IsMatch(login, @"\A[a-z0-9][a-z0-9._-]{2,31}\z") || reserved || current == login)
            throw new Rule("账号限 3 至 32 位字母、数字、点、下划线或短横线，不可使用系统账号或修改自己");
    }
    public static bool ShouldBlockGrants(bool enabled, string previousRole, string role, bool resetPassword)
        => !enabled || previousRole != role || resetPassword;
    public static bool Emergency(string role, bool granted) => role == "leader" && granted;
}
