using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Net.Sockets;

internal sealed class Collector(CollectorSettings cfg)
{
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web){UnmappedMemberHandling=System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow};
    readonly IMachineReader reader=new IndustrialReader(cfg);
    readonly MachinePoint point=new(cfg.Machine,cfg.Protocol,cfg.Point);
    readonly string queue=Path.GetFullPath(cfg.Spool);
    int count;
    public static async Task<int> Run(string file,bool once)
    {
        var config=JsonSerializer.Deserialize<CollectorSettings>(await File.ReadAllTextAsync(file),Wire)
          ??throw new InvalidDataException("请指定采集配置文件");
        config.Validate();
        var collector=new Collector(config);
        return await collector.Start(once);
    }
    async Task<int> Start(bool once)
    {
        Directory.CreateDirectory(queue);
        using var exclusive=new FileStream(Path.Combine(queue,"collector.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var identity=Path.Combine(queue,"source.json");
        var text=JsonSerializer.Serialize(new{point,cfg.Server,cfg.Host,cfg.Port,cfg.Slave,cfg.Function,cfg.Address,cfg.Length,
            cfg.Total,cfg.Rejects,cfg.Running,cfg.Weight,cfg.CounterWords,cfg.LowWordFirst,cfg.GramsPerUnit});
        if(cfg.EnergyPerUnit!=null)text=JsonSerializer.Serialize(new {source=text,cfg.EnergyPerUnit});
        if(File.Exists(identity)&&File.ReadAllText(identity)!=text)
            throw new InvalidDataException("采集来源不符，请为新来源指定独立目录");
        if(!File.Exists(identity))File.WriteAllText(identity,text);
        count=Directory.EnumerateFiles(queue,"*.pending").Count();
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseProxy=false})
           {BaseAddress=new Uri(cfg.Server),Timeout=TimeSpan.FromSeconds(10)};
        client.DefaultRequestHeaders.Add("X-Mes","1");
        using var stop=new CancellationTokenSource();
        Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;stop.Cancel();};
        if(once)
        {
            var good=await Sample(stop.Token);
            var sent=await Flush(client,stop.Token);
            return good&&sent&&count==0?0:2;
        }
        var capture=Loop(async ct=>{await Sample(ct);return cfg.IntervalSeconds;},stop.Token);
        var send=Loop(async ct=>await Flush(client,ct)?1:10,stop.Token);
        var done=await Task.WhenAny(capture,send);
        stop.Cancel();
        try{await Task.WhenAll(capture,send);}catch(OperationCanceledException)when(done.IsCanceled){}
        return 0;
    }
    static async Task Loop(Func<CancellationToken,Task<int>> run,CancellationToken ct)
    {
        while(!ct.IsCancellationRequested)
            await Task.Delay(TimeSpan.FromSeconds(await run(ct)),ct);
    }
    async Task<bool> Sample(CancellationToken ct)
    {
        if(Volatile.Read(ref count)>=cfg.Capacity)
        {
            Console.Error.WriteLine("队列已满，保留旧样本并暂停采样");return false;
        }
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        Reading sample;
        try
        {
            sample=await reader.ReadAsync(point,deadline.Token);
            SignalPolicy.Validate(sample.Observed,DateTimeOffset.UtcNow,sample.Total,sample.Rejects,sample.Running,sample.Grams,null);
        }
        catch(Exception ex)when(ex is IOException or SocketException or OperationCanceledException or InvalidDataException or Rule or OverflowException)
        {
            ct.ThrowIfCancellationRequested();
            sample=new(Guid.NewGuid(),DateTimeOffset.UtcNow,Fault:ex is InvalidDataException or Rule or OverflowException?"数据异常":"通信失败");
            Console.Error.WriteLine(sample.Fault);
        }
        var path=Path.Combine(queue,$"{sample.Observed.UtcTicks:D19}-{sample.Id:N}");
        using(var file=new FileStream(path+".tmp",FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            JsonSerializer.Serialize(file,sample,Wire);
            file.Flush(true);
        }
        File.Move(path+".tmp",path+".pending");
        Interlocked.Increment(ref count);
        return sample.Fault==null;
    }
    async Task<bool> Flush(HttpClient http,CancellationToken ct)
    {
        if(Volatile.Read(ref count)==0)return true;
        var files=Directory.EnumerateFiles(queue,"*.pending").Order(StringComparer.Ordinal).Take(100).ToArray();
        if(files.Length==0)return true;
        var rows=files.Select(f=>JsonSerializer.Deserialize<Reading>(File.ReadAllBytes(f),Wire)??throw new InvalidDataException()).ToArray();
        try
        {
            var key=(await File.ReadAllTextAsync(cfg.TokenFile,ct)).Trim();
            if(key.Length!=64||!key.All(Uri.IsHexDigit)){Console.Error.WriteLine("密钥格式错误");return false;}
            http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",key);
            using var response=cfg.EnergyPerUnit is decimal factor
                ? await http.PostAsJsonAsync("/api/v1/energy/push",new EnergyBatch(cfg.Machine,cfg.Point,
                    rows.Select(s=>new EnergySample(s.Id,s.Observed,s.Total*factor,s.Fault)).ToArray()),ct)
                : await http.PostAsJsonAsync("/api/v1/telemetry/push",
                new ReadingBatch(cfg.Machine,cfg.Protocol,cfg.Point,rows),ct);
            if(!response.IsSuccessStatusCode)
            {
                Console.Error.WriteLine($"上报失败 HTTP {(int)response.StatusCode}，保留队列 {count}");return false;
            }
            using var result=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            if(!result.RootElement.TryGetProperty("accepted",out var accepted)||accepted.GetInt32()!=files.Length)
                throw new InvalidDataException();
        }
        catch(Exception e)when(e is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidDataException or InvalidOperationException or FormatException)
        {
            ct.ThrowIfCancellationRequested();Console.Error.WriteLine($"未获有效回执，保留队列 {count}");return false;
        }
        foreach(var path in files){File.Delete(path);Interlocked.Decrement(ref count);}
        Console.WriteLine($"已确认 {files.Length}，待补传 {count}");return true;
    }
}
