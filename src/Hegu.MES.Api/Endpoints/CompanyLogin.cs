using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography.X509Certificates;

// OIDC authenticates a subject. Only the local account transaction may issue a MES session.
internal sealed class CompanyLogin
{
    const string Scheme = "company";
    const string Callback = "/auth/company/callback";
    readonly string origin = "";
    readonly string cookie;
    public CompanyLogin(AuthenticationBuilder auth, Func<string,string> env, string factory, bool demo, AccessGate gate)
    {
        cookie = "__Host-hegu-login-" + (factory=="" ? "MAIN" : factory);
        var issuer = env("MES_OIDC_AUTHORITY");
        if (issuer=="") return;
        origin = env("MES_OIDC_ORIGIN");
        if (demo || !Https(issuer) || !Https(origin) || new Uri(origin).GetLeftPart(UriPartial.Authority)!=origin)
            throw new InvalidOperationException("单点登录需要正式 HTTPS 入口和签发者地址，入口不能含路径");
        var client = env("MES_OIDC_CLIENT_ID");
        var secret = File.ReadAllText(env("MES_OIDC_SECRET_FILE")).Trim();
        var map = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(env("MES_OIDC_USERS_FILE")));
        if (client=="" || secret=="" || map==null || map.Count==0 ||
            map.Any(x=>string.IsNullOrWhiteSpace(x.Key) || (x.Value!="qc" && !Regex.IsMatch(x.Value,@"\A[a-z0-9][a-z0-9._-]{2,31}\z"))))
            throw new InvalidOperationException("请核对 OIDC 客户端及主体映射");
        auth.AddOpenIdConnect(Scheme,o=>
        {
            o.Authority=issuer;
            o.ClientId=client;
            o.ClientSecret=secret;
            o.CallbackPath=Callback;
            o.ResponseType=OpenIdConnectResponseType.Code;
            o.ResponseMode=OpenIdConnectResponseMode.Query;
            o.RequireHttpsMetadata=true;
            if (env("MES_OIDC_CA_FILE")!="")
            {
                var ca = X509Certificate2.CreateFromPem(File.ReadAllText(env("MES_OIDC_CA_FILE")));
                o.BackchannelHttpHandler = new SocketsHttpHandler {
                    AllowAutoRedirect=false,
                    SslOptions = new() {
                        CertificateChainPolicy = new() {
                            TrustMode=X509ChainTrustMode.CustomRootTrust, CustomTrustStore={ca}
                        }
                    }
                };
            }
            o.MapInboundClaims=false;
            o.UsePkce=true;
            o.SaveTokens=false;
            o.Scope.Clear();
            o.Scope.Add("openid");
            o.RemoteAuthenticationTimeout=TimeSpan.FromMinutes(5);
            o.Events=new OpenIdConnectEvents
            {
                OnRedirectToIdentityProvider=c=>{
                    c.ProtocolMessage.RedirectUri=origin+Callback;
                    return Task.CompletedTask;
                },
                OnTokenValidated=c=>{
                    if (!Available(c.HttpContext) || c.SecurityToken.Issuer!=issuer ||
                        c.Principal?.FindFirst("sub")?.Value is not string sub || !map.ContainsKey(sub))
                        c.Fail("未授权的身份");
                    return Task.CompletedTask;
                },
                OnTicketReceived=async c=>{
                    var ctx=c.HttpContext;
                    var sub=c.Principal!.FindFirst("sub")!.Value;
                    var ticket=await ctx.RequestServices.GetRequiredService<Accounts>().Ticket(map[sub],gate.OnSite(ctx),ctx.RequestAborted);
                    if (ticket!=null)
                        ctx.Response.Cookies.Append(cookie,ticket,new CookieOptions {
                            HttpOnly=true, Secure=true, SameSite=SameSiteMode.Lax, Path="/", MaxAge=TimeSpan.FromMinutes(2)
                        });
                    else
                    {
                        Clear(ctx);
                        await ctx.RequestServices.GetRequiredService<Accounts>().LogCompanyFailure(gate.OnSite(ctx),ctx.RequestAborted);
                    }
                    c.HandleResponse();
                    ctx.Response.Redirect(ticket==null ? "/?auth=failed" : "/?auth=company");
                },
                OnRemoteFailure=async c=>{
                    var ctx=c.HttpContext;
                    await ctx.RequestServices.GetRequiredService<Accounts>().LogCompanyFailure(gate.OnSite(ctx),ctx.RequestAborted);
                    Clear(c.HttpContext);
                    c.HandleResponse();
                    c.Response.Redirect("/?auth=failed");
                }
            };
        });
    }
    static bool Https(string address) => Uri.TryCreate(address,UriKind.Absolute,out var uri) &&
        uri.Scheme=="https" && uri.UserInfo=="" && uri.Query=="" && uri.Fragment=="";

    public bool Available(HttpContext c) => origin!="" && c.Request.IsHttps &&
        string.Equals("https://"+c.Request.Host,origin,StringComparison.OrdinalIgnoreCase) &&
        !c.Request.Headers.UserAgent.ToString().Contains("HeguPDA/");
    public string Read(HttpContext c) => Available(c) ? c.Request.Cookies[cookie]??"" : "";
    public void Clear(HttpContext c)
    {
        if (origin!="") c.Response.Cookies.Delete(cookie,new CookieOptions{Secure=true,HttpOnly=true,Path="/"});
    }
    public void Map(WebApplication app)
    {
        if (origin=="") return;
        app.MapGet("/auth/company", (HttpContext c) => {
            c.Response.Headers.CacheControl="no-store";
            if (!Available(c) || c.User.Identity?.IsAuthenticated==true) return Results.Forbid();
            Clear(c);
            return Results.Challenge(new AuthenticationProperties { RedirectUri="/" },[Scheme]);
        }).AllowAnonymous();
    }
}
