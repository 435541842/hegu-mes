using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;
using System.Text.RegularExpressions;

static class MobileEndpoints
{
    const string Claim="pda-proof";
    static string Cookie(string site)=>"hegu_pda_"+site;
    static int Version(HttpContext c)
    {
        var match=Regex.Match(c.Request.Headers.UserAgent.ToString(),@"(?:^| )HeguPDA/([0-9]{1,8})(?: |$)");
        return match.Success?int.Parse(match.Groups[1].Value):0;
    }

    public static void Guard(WebApplication app,IPda pda,string site)
    {
        app.Use(async(c,next)=>{
            if((c.Request.Path.StartsWithSegments("/api") || c.Request.Path.StartsWithSegments("/updates")) &&
               c.Request.Path!="/api/v1/pda/activate")
            {
                var proof=c.Request.Cookies[Cookie(site)]??"";
                var bound=c.User.FindFirstValue(Claim);
                if(proof!="" || bound!=null || c.Request.Headers.UserAgent.ToString().Contains("HeguPDA/"))
                {
                    try
                    {
                        var hash=Terminals.Hash(proof);
                        if(bound!=null && bound!=hash)throw new Rule("请重新登录本机",403);
                        c.Items["pda"]=await pda.Check(proof,Version(c),c.User.Identity?.Name,TerminalRequest.Browser(c));
                        c.Items[Claim]=hash;
                    }
                    catch(Rule)
                    {
                        c.Response.Headers["X-Mes-Pda"]="locked";
                        throw;
                    }
                }
            }
            await next();
        });
    }

    public static ClaimsPrincipal Bind(HttpContext c,ClaimsPrincipal user)
    {
        if(c.Items[Claim] is string proof)
            ((ClaimsIdentity)user.Identity!).AddClaim(new Claim(Claim,proof));
        return user;
    }

    public static void Map(RouteGroupBuilder api,IPda pda,string site,bool demo)
    {
        api.MapPost("/pda/activate",async(HttpContext c,PdaActivation body)=>{
            if(!Guid.TryParseExact(TerminalRequest.Browser(c),"D",out var id))
                throw new Rule("请从未登录的 PDA 激活",403);
            var token=await pda.Activate(body,id,Version(c));
            await c.SignOutAsync("mes");
            c.Response.Cookies.Append(Cookie(site),token,new CookieOptions{
                Secure=!demo||c.Request.IsHttps,HttpOnly=true,SameSite=SameSiteMode.Strict,Path="/",MaxAge=TimeSpan.FromDays(365)
            });
            return Results.Json(new{site});
        }).AllowAnonymous().WithSummary("现场激活手持终端");
        api.MapGet("/pda/fleet",async(HttpContext c,string? factory,string? q,int? page)=>
            Results.Json(await pda.List(Staff.Read(c.User),factory??site,q??"",page??0)))
            .RequireAuthorization().WithSummary("按工厂查看手持终端和登记历史");
        api.MapPost("/pda/manage",async(HttpContext c,PdaChange body)=>
            Results.Json(await pda.Manage(Staff.Read(c.User),body)))
            .RequireAuthorization().WithSummary("登记、重发、升级策略与停用手持终端");
    }
}
