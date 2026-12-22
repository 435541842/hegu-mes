namespace Hegu.MES.Domain;

public record QualityLimit(string Name,string Unit,decimal? Low,decimal? High);
public record SampleVerdict(int Defects,bool Passed);

public sealed record SamplingPlan(int Samples,int Accept,QualityLimit[] Tests)
{
    public void Validate()
    {
        if(Samples is <1 or >50 || Accept<0 || Accept>=Samples || Tests is not { Length: >=1 and <=12 })
            throw new Rule("抽样须为 1–50 件，允许不合格件数须小于样本数，项目须为 1–12 项");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var t in Tests)
        {
            if(t==null || !Valid(t.Name,40) || !Valid(t.Unit,12) || !names.Add(t.Name)
                || !Number(t.Low) || !Number(t.High) || t.Low>t.High)
                throw new Rule("项目名称须唯一，请核对单位及上下限，最多四位小数");
        }
    }
    static bool Valid(string? v,int length)=>!string.IsNullOrWhiteSpace(v) && v==v.Trim() && v.Length<=length && !v.Any(char.IsControl);
    static bool Number(decimal? v)=>v is >=-10000000 and <=10000000 && decimal.Round(v.Value,4)==v;
    // Each row is one physical sample. Multiple failed characteristics count once.
    public SampleVerdict Evaluate(decimal?[][] readings)
    {
        Validate();
        if(readings==null || readings.Length!=Samples)throw new Rule("请按规定数量抽样");
        var defects=0;
        foreach(var row in readings)
        {
            if(row==null || row.Length!=Tests.Length || !row.All(Number))throw new Rule("请完整记录每件样品各项目实测值，最多四位小数");
            if(Tests.Where((t,i)=>row[i]<t.Low || row[i]>t.High).Any())defects++;
        }
        return new(defects,defects<=Accept);
    }
}

public record ControlBand(decimal Center,decimal Lower,decimal Upper,bool Signal)
{
    // Individual chart of inspection means. Last point is excluded from the baseline.
    public static ControlBand? Calculate(decimal[] points)
    {
        if(points.Length<6)return null;
        var prior=points[..^1];
        var center=prior.Average();
        var width=3m*prior.Zip(prior.Skip(1),(a,b)=>Math.Abs(a-b)).Average()/1.128m;
        return new(center,center-width,center+width,Math.Abs(points[^1]-center)>width);
    }
}
