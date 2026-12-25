namespace Hegu.MES.Domain;

public sealed record InspectionResult(bool Passed, string Note)
{
    public static bool InProcess(bool metal, bool seal, bool weightOk, decimal grams)
    {
        if (grams <= 0 || grams > 1000000 || decimal.Round(grams, 3) != grams)
            throw new Rule("请输入实测克重，最多三位小数");
        return metal && seal && weightOk;
    }

    public void Check(string kind, bool photo)
    {
        if (!Passed && string.IsNullOrWhiteSpace(Note)) throw new Rule("请记录异常原因");
        if (Note.Length > 200) throw new Rule("说明不能超过 200 字");
        if (!photo && IndustryCatalog.Production.PhotoChecks.Contains(kind)) throw new Rule("请拍照留档");
    }
}
