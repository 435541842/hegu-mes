using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;

sealed class ErpSender(string cs,bool demo,ILogger<ErpSender> log):BackgroundService
{
    sealed record Target(string Client,string Url,string Token);
    static readonly JsonSerializerOptions Wire=new(JsonSerializerDefaults.Web);
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var config=Environment.GetEnvironmentVariable("MES_ERP_TARGETS");
        if(string.IsNullOrWhiteSpace(config))return;
        Target[] targets;
        try{
            targets=JsonSerializer.Deserialize<Target[]>(config,Wire)??[];
            if(targets.Length>30 || targets.Select(t=>t.Client).Distinct().Count()!=targets.Length ||
                targets.Any(t=>!GroupWorkflow.Code(t.Client) || !Uri.TryCreate(t.Url,UriKind.Absolute,out var uri)
                || uri.UserInfo!="" || uri.Fragment!="" || uri.Query!="" ||
                (uri.Scheme!="https" && !(demo && uri.Scheme=="http" && uri.Host=="127.0.0.1")) ||
                string.IsNullOrEmpty(t.Token) || t.Token.Length<24 || t.Token.Any(char.IsControl)))
                throw new JsonException();
        }catch(Exception){
            log.LogError("ERP 推送配置无效，未启动推送。请检查 MES_ERP_TARGETS");
            return;
        }
        await using var pool=TransferStorage.Pool(cs);
        using var http=new HttpClient(new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,
            PooledConnectionLifetime=TimeSpan.FromMinutes(5)}){Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=16384};
        await Task.WhenAll(targets.Select(t=>Loop(t,pool,http,stop)));
    }

    async Task Loop(Target target,NpgsqlDataSource pool,HttpClient http,CancellationToken stop)
    {
        while(!stop.IsCancellationRequested){
            try{
                JsonObject row;
                await using(var conn=await pool.OpenConnectionAsync(stop)){
                    await using var tx=await conn.BeginTransactionAsync(stop);
                    var db=new Db(conn);
                    row=await ErpDelivery.Claim(db,target.Client,true);
                    if(row.Count>0)await ErpStore.Log(db,target.Client,"Worker","push",row.Str("id"),"发送中",row.Str("topic"));
                    await tx.CommitAsync(stop);
                }
                if(row.Count==0){await Task.Delay(1600,stop);continue;}
                var id=Guid.Parse(row.Str("id"));
                var lease=Guid.Parse(row.Str("lease"));
                ErpAck ack;
                try{
                    using var request=new HttpRequestMessage(HttpMethod.Post,target.Url){Content=JsonContent.Create(row)};
                    request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",target.Token);
                    request.Headers.Add("Idempotency-Key",id.ToString());
                    request.Headers.Add("X-Mes","1");
                    using var response=await http.SendAsync(request,stop);
                    response.EnsureSuccessStatusCode();
                    var result=await response.Content.ReadFromJsonAsync<ErpAck>(Wire,stop);
                    if(result==null || result.Id!=id || result.Lease!=lease || result.Accepted==null ||
                       result.Accepted==true && string.IsNullOrWhiteSpace(result.Document))
                        throw new JsonException();
                    ack=result;
                }catch(Exception ex) when(!stop.IsCancellationRequested){
                    var error=ex is HttpRequestException {StatusCode:not null} h ? "HTTP "+(int)h.StatusCode :
                        ex is JsonException ? "网关回执格式或标识错误" : "连接失败或超时";
                    ack=new ErpAck(id,lease,false,Error:error);
                }
                await using(var conn=await pool.OpenConnectionAsync(stop)){
                    await using var tx=await conn.BeginTransactionAsync(stop);
                    var db=new Db(conn);
                    var receipt=await ErpDelivery.Confirm(db,target.Client,ack);
                    await ErpStore.Log(db,target.Client,"Worker","ack",id.ToString(),receipt.Str("status"),row.Str("topic"));
                    await tx.CommitAsync(stop);
                }
            }catch(Exception ex) when(!stop.IsCancellationRequested){
                log.LogWarning("ERP {Client} 消息暂未完成 {Kind}",target.Client,ex.GetType().Name);
                await Task.Delay(2500,stop);
            }
        }
    }
}
