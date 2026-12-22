using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;

internal static class SessionEndpoints
{
    public static void Map(RouteGroupBuilder api, Accounts users, AccessGate gate, (string Code, string Name) identity, bool demo, bool docs, ReadModels read, CompanyLogin company)
    {
        var roles = People.Roles;
        api.MapGet("/session", (HttpContext c) =>
        {
            var person = c.User.Identity?.IsAuthenticated == true ? Staff.Read(c.User) : null;
            var onsite = gate.OnSite(c);
            if(c.Items["pda"] is string code)c.Response.Headers["X-Mes-Device"]=code;
            return new SessionResponse(demo, docs && onsite && c.User.IsInRole("admin"), onsite, AccessGate.Management,
                person?.Login, person?.Name, person?.Role, person == null ? null : roles.GetValueOrDefault(person.Role, "自定义角色"),
                person?.Emergency, person?.IsDemo, roles,identity.Code,identity.Name,
                person==null || !onsite?null:Terminals.Hash(person.SessionId.ToString()),company.Available(c),company.Read(c)!="");
        }).AllowAnonymous();
        api.MapPost("/login", async (HttpContext c, LoginRequest body, LoginValidator validator) =>
        {
            var ticket = company.Read(c);
            company.Clear(c);
            var staff = await users.Authenticate(validator.Check(body), gate.OnSite(c), ticket);
            await c.SignInAsync("mes", MobileEndpoints.Bind(c,staff.Principal()));
            return Results.Ok(new LoginResponse(staff.Login, roles.GetValueOrDefault(staff.Role, "自定义角色")));
        }).Produces<LoginResponse>().AllowAnonymous();
        api.MapPost("/accounts", async (HttpContext c, JsonObject body) =>
        {
            await users.Manage(Staff.Read(c.User), body);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization();
        api.MapPost("/terminal", async (HttpContext c, JsonObject body) =>
        {
            var (result, token) = await users.Device(Staff.Read(c.User), body, TerminalRequest.Browser(c));
            if (token != null) c.Response.Cookies.Append(TerminalRequest.Cookie, token, new CookieOptions
            {
                HttpOnly = true,
                Secure = !demo || c.Request.IsHttps,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                MaxAge = TimeSpan.FromDays(365)
            });
            return Results.Json(result);
        }).RequireAuthorization();
        api.MapPost("/logout", async (HttpContext c) =>
        {
            if (c.User.Identity?.IsAuthenticated == true)
            {
                await users.Logout(Staff.Read(c.User), gate.OnSite(c));
            }
            company.Clear(c);
            await c.SignOutAsync("mes"); return Results.Ok();
        }).AllowAnonymous();
        api.MapGet("/access-log", async (HttpContext c) =>
        {
            if (!c.User.IsInRole("admin")) throw new Rule("仅管理员可查看访问记录", 403);
            return new ApiProtocol.Projection(await read.AccessLog(c.RequestAborted));
        }).RequireAuthorization();
    }
}
