namespace Hegu.MES.Infrastructure;

using System.Diagnostics;
using System.Net.NetworkInformation;

internal sealed record HostReading(double? ProcessCpu, long WorkingSet, double? HostCpu,
    double? MemoryUsed, long? DiskFree, long? DiskTotal, long? RxPerSecond, long? TxPerSecond);

internal sealed class HostProbe
{
    private long lastTick;
    private TimeSpan lastCpu;
    private (long total, long idle)? previous;
    private (long rx,long tx)? network;

    internal static (long total, long idle) CpuTicks(string line)
    {
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var n = fields.Skip(1).Take(8).Select(long.Parse).ToArray();
        if (fields[0] != "cpu" || n.Length < 5) throw new FormatException();
        return (n.Sum(), n[3] + n[4]);
    }

    internal static double? CpuUsage((long total,long idle)? prior, (long total,long idle) current)
    {
        if (prior is not { } p || current.total <= p.total || current.idle < p.idle) return null;
        return Math.Round(Math.Clamp(100d * (1 - (double)(current.idle-p.idle)/(current.total-p.total)),0,100),1);
    }

    internal static double? Memory(IEnumerable<string> lines)
    {
        var fields = lines.Select(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(x => x.Length>=2 && x[0] is "MemTotal:" or "MemAvailable:")
            .ToDictionary(x => x[0], x => long.Parse(x[1]));
        return fields.TryGetValue("MemTotal:",out var total) && fields.TryGetValue("MemAvailable:",out var free)
            && total>0 && free>=0 && free<=total ? Math.Round(100d*(total-free)/total,1) : null;
    }

    public HostReading Read()
    {
        using var process = Process.GetCurrentProcess();
        var now = Stopwatch.GetTimestamp();
        double seconds = lastTick == 0 ? 0 : Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds;
        var cpu = process.TotalProcessorTime;
        double? processCpu = seconds <= 0 ? null : Math.Round(Math.Clamp(
            (cpu-lastCpu).TotalSeconds*100/seconds/Environment.ProcessorCount,0,100),1);
        lastTick = now;
        lastCpu = cpu;
        double? host = null, memory = null;
        long? diskFree=null,diskTotal=null,rx=null,tx=null;
        if (OperatingSystem.IsLinux())
        {
            try
            {
                var current = CpuTicks(File.ReadLines("/proc/stat").First());
                host = CpuUsage(previous,current);
                previous = current;
                memory = Memory(File.ReadLines("/proc/meminfo"));
            }
            catch (Exception) { previous = null; }
        }
        try
        {
            var path = Path.GetFullPath(TransferStorage.Root ?? AppContext.BaseDirectory);
            var drive = DriveInfo.GetDrives().Where(d => (path + "/").StartsWith(d.Name.TrimEnd('/') + "/",StringComparison.Ordinal))
                .MaxBy(d => d.Name.Length);
            if (drive is not null) { diskFree = drive.AvailableFreeSpace; diskTotal = drive.TotalSize; }
        }
        catch (Exception) { diskFree = diskTotal = null; }
        try
        {
            var devices = NetworkInterface.GetAllNetworkInterfaces()
                .Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(x => x.GetIPStatistics()).ToArray();
            var bytes = (rx:devices.Sum(x=>x.BytesReceived),tx:devices.Sum(x=>x.BytesSent));
            if (seconds>0 && network is { } last && bytes.rx>=last.rx && bytes.tx>=last.tx)
            {
                rx = (long)((bytes.rx-last.rx)/seconds);
                tx = (long)((bytes.tx-last.tx)/seconds);
            }
            network = devices.Length>0 ? bytes : null;
        }
        catch (Exception) { network = null; }
        return new(processCpu,process.WorkingSet64,host,memory,diskFree,diskTotal,rx,tx);
    }
}
