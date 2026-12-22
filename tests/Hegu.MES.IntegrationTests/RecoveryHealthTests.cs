using Hegu.MES.Infrastructure;
using System.Text.Json;

namespace Hegu.MES.IntegrationTests;

public sealed class RecoveryHealthTests
{
    [Fact]
    public void NoEvidenceDoesNotCountAsMeetingTargets()
    {
        var idle=RecoveryHealth.Evaluate("",1000,15,60,48);
        Assert.False(idle.Enabled);
        Assert.Null(idle.AgeSeconds);
        Assert.Null(idle.Drill);
    }

    [Fact]
    public void ClockSkewCorruptionFailureAndThresholdsAreDistinct()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            const long now=1800000000;
            const string id="mes-20261222T111111Z-012345abcdef";
            string FileName(string name)=>Path.Combine(dir.FullName,name+".json");
            void Write(string job,long at,long point,int duration,bool failed=false,string key=id)
            {
                var last=new RecoveryEvent(true,at,duration,point,key);
                RecoveryEvent[] history=failed?[new(false,now,1,null,null),last]:[last];
                File.WriteAllText(FileName(job),JsonSerializer.Serialize(new RecoveryLog(last,history)));
            }
            RecoveryHealth Read(long clock=now)=>RecoveryHealth.Evaluate(dir.FullName,clock,15,60,48);
            Assert.Equal(2,Read().Issues.Length);
            Write("snapshot",now-10,now-900,890);
            Write("drill",now,now-4000,3600);
            Assert.Empty(Read().Issues);
            Assert.Contains("异地副本已超出 RPO 目标",Read(now+1).Issues);
            Assert.Contains("恢复演练记录已过期",Read(now+172801).Issues);
            Write("drill",now,now-4000,3601,true);
            Assert.Equal(2,Read().Issues.Length);
            Assert.Null(Read(now-1).Drill);
            Write("snapshot",now,now-5,5,false,"sensitive-path");
            Assert.Null(Read().Snapshot);
            File.WriteAllText(FileName("drill"),"{");
            Assert.Null(Read().Drill);
        }
        finally { dir.Delete(true); }
    }
}
