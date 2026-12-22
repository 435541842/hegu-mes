namespace Hegu.MES.Infrastructure;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

sealed record NoticeRoute(string Key, string Channel, string Stamp);
sealed class NoticeChannels : IDisposable
{
    sealed record Target(string Factory, string Key, string Channel, string Url="", string Secret="",
        string Host="", int Port=587, string User="", string From="", string To="");
    readonly Dictionary<string,Target> targets = new();
    readonly bool local;
    readonly HttpClient http = new(new SocketsHttpHandler {
        AllowAutoRedirect=false, UseCookies=false, PooledConnectionLifetime=TimeSpan.FromMinutes(5)
    }) { MaxResponseContentBufferSize=16384,Timeout=TimeSpan.FromSeconds(10) };
    public bool Invalid { get; }
    public void Dispose() => http.Dispose();
    static string Stamp(Target t) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(t)));
    public IEnumerable<NoticeRoute> Routes => targets.Values.Select(t => new NoticeRoute(t.Key,t.Channel,Stamp(t)));

    static bool Robot(Uri uri, string host, string path, string prefix) =>
        uri.Host==host && uri.IsDefaultPort && uri.AbsolutePath==path &&
        uri.Query.StartsWith(prefix,StringComparison.Ordinal) &&
        uri.Query.Length>prefix.Length && !uri.Query.Contains('&');

    public NoticeChannels(string factory,bool demo,bool test,string json)
    {
        local = demo && test;
        if (string.IsNullOrWhiteSpace(json) || demo && !test) return;
        try
        {
            var list = JsonSerializer.Deserialize<Target[]>(json,JsonSerializerOptions.Web) ?? throw new JsonException();
            if (list.Length>48) throw new JsonException();
            foreach (var t in list)
            {
                if (t.Factory!=factory || !Regex.IsMatch(t.Key,@"\A[A-Za-z0-9_-]{1,36}\z") ||
                    t.Secret.Any(char.IsControl) || t.To.Any(char.IsControl)) throw new JsonException();
                if (t.Channel=="邮件")
                {
                    if (string.IsNullOrWhiteSpace(t.Host) || t.Port is <1 or >65535 || (local ? t.Host!="127.0.0.1" :
                        string.IsNullOrEmpty(t.User) || string.IsNullOrEmpty(t.Secret))) throw new JsonException();
                    _ = new MailAddress(t.From);
                    _ = new MailAddress(t.To);
                }
                else
                {
                    if (!Uri.TryCreate(t.Url,UriKind.Absolute,out var uri) || uri.UserInfo!="" || uri.Fragment!="" ||
                        (local ? uri.Scheme!="http" || uri.Host!="127.0.0.1" : uri.Scheme!="https")) throw new JsonException();
                    bool valid = t.Channel switch {
                        "企业微信" => local || Robot(uri,"qyapi.weixin.qq.com","/cgi-bin/webhook/send","?key="),
                        "钉钉" => local || Robot(uri,"oapi.dingtalk.com","/robot/send","?access_token="),
                        "短信" => t.Secret.Length>=24 && t.To.Length is >0 and <=64 && uri.Query=="",
                        _ => false
                    };
                    if (!valid) throw new JsonException();
                }
                targets.Add(t.Key,t);
            }
        }
        catch(Exception) { targets.Clear(); Invalid=true; }
    }

    public async Task<string> Send(JsonObject job,CancellationToken stop)
    {
        if (!targets.TryGetValue(job.Str("target"),out var t) || Stamp(t)!=job.Str("stamp"))
            return "渠道缺失或已变更，请重新发布策略";
        string text=job.Str("body"), id=job.Str("id");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var ct=timeout.Token;
        try
        {
            if(t.Channel=="邮件")
            {
                using var mail=new MailMessage(t.From,t.To,"禾谷 MES · 运维工单 #"+job.Str("alert"),text);
                mail.Headers.Add("X-Mes-Notification",id);
                using var smtp=new SmtpClient(t.Host,t.Port){EnableSsl=!local,UseDefaultCredentials=false};
                if (!local) smtp.Credentials=new NetworkCredential(t.User,t.Secret);
                await smtp.SendMailAsync(mail,ct);
                return "";
            }
            var url=t.Url;
            if(t.Channel=="钉钉" && t.Secret!="")
            {
                var ms=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var hash=HMACSHA256.HashData(Encoding.UTF8.GetBytes(t.Secret),Encoding.UTF8.GetBytes(ms+"\n"+t.Secret));
                url+=(url.Contains('?')?"&":"?")+"timestamp="+ms+"&sign="+Uri.EscapeDataString(Convert.ToBase64String(hash));
            }
            using var req=new HttpRequestMessage(HttpMethod.Post,url);
            req.Headers.Add("Idempotency-Key",id);
            if(t.Channel=="短信")
            {
                req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",t.Secret);
                req.Content=JsonContent.Create(new { id,to=t.To,text });
            }
            else req.Content=JsonContent.Create(new {msgtype="text",text=new {content=text}});
            using var response=await http.SendAsync(req,ct);
            if(!response.IsSuccessStatusCode) return "HTTP "+(int)response.StatusCode;
            var ack=await response.Content.ReadFromJsonAsync<JsonObject>(ct);
            if (t.Channel=="短信")
                return ack?.Str("id")==id && ack["accepted"]?.GetValue<bool>()==true ? "" : "短信网关未确认受理";
            return ack?["errcode"]?.GetValue<int>()==0 ? "" : "机器人未确认受理";
        }
        catch(Exception e) when(!stop.IsCancellationRequested)
        {
            return e is JsonException or InvalidOperationException ? "回执格式错误" :
                e is SmtpException ? "邮件服务未确认受理" : "连接失败或超时";
        }
    }
}
