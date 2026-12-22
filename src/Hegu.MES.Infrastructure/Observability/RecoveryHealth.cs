namespace Hegu.MES.Infrastructure;

using System.Text.Json;
using System.Text.RegularExpressions;

// The local exporter is the only writer. Never expose root paths, process output or credentials.
internal sealed record RecoveryEvent(bool Ok,long At,int Seconds,long? Point,string? Id);
internal sealed record RecoveryLog(RecoveryEvent? Last,RecoveryEvent[] History);
internal sealed record RecoveryHealth(bool Enabled,int RpoMinutes,int RtoMinutes,int ValidHours,
    RecoveryLog? Snapshot,RecoveryLog? Drill,long? AgeSeconds,string[] Issues)
{
    static RecoveryLog? Read(string directory,string name,long now)
    {
        try
        {
            var file=new FileInfo(Path.Combine(directory,name+".json"));
            if (!file.Exists || file.LinkTarget!=null || file.Length is <=0 or >16384) return null;
            using var stream=file.OpenRead();
            var log=JsonSerializer.Deserialize<RecoveryLog>(stream,JsonSerializerOptions.Web);
            if(log?.History is not {Length: >0 and <=12} || log.Last is {Ok:false}) return null;
            bool Valid(RecoveryEvent? e) => e is {At:>0,Seconds:>0} && e.At<=now &&
                (e.Ok ? e.Point is >0 && e.Point<=e.At && e.Id!=null &&
                    Regex.IsMatch(e.Id,@"\Ames-[0-9]{8}T[0-9]{6}Z-[a-f0-9]{12}\z") :
                    e.Point==null && e.Id==null);
            if(!log.History.All(Valid) || log.Last!=null && !Valid(log.Last)) return null;
            if(log.History[0].Ok && log.Last!=log.History[0]) return null;
            return log;
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    internal static RecoveryHealth Load() => Evaluate(Environment.GetEnvironmentVariable("MES_DR_STATUS")??"",
        DateTimeOffset.UtcNow.ToUnixTimeSeconds(),TransferStorage.Setting("MES_RPO_MINUTES",15,1,10080),
        TransferStorage.Setting("MES_RTO_MINUTES",60,1,10080),TransferStorage.Setting("MES_DR_VALID_HOURS",48,1,8760));

    internal static RecoveryHealth Evaluate(string directory,long now,int rpo,int rto,int validHours)
    {
        if(directory=="") return new(false,rpo,rto,validHours,null,null,null,[]);
        var backup=Path.IsPathFullyQualified(directory)?Read(directory,"snapshot",now):null;
        var restore=Path.IsPathFullyQualified(directory)?Read(directory,"drill",now):null;
        var age=now-backup?.Last?.Point;
        var issues=new List<string>();
        if (backup?.History[0].Ok==false) issues.Add("最近一次备份或异地回读失败");
        if (age==null) issues.Add("缺少有效异地备份记录");
        else if (age>rpo*60L) issues.Add("异地副本已超出 RPO 目标");
        if (restore?.History[0].Ok==false) issues.Add("最近一次恢复演练失败");
        if (restore?.Last==null) issues.Add("缺少有效恢复演练记录");
        else
        {
            if(now-restore.Last.At>validHours*3600L) issues.Add("恢复演练记录已过期");
            if(restore.Last.Seconds>rto*60L) issues.Add("恢复演练耗时超出 RTO 目标");
        }
        return new(true,rpo,rto,validHours,backup,restore,age,issues.ToArray());
    }
}
