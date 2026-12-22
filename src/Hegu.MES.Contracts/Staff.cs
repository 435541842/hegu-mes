namespace Hegu.MES.Contracts;

using System.Security.Claims;
public sealed record Staff(string Login, string Role, string Name, string Version, bool Emergency)
{
    public Guid SessionId { get; init; }
    public bool IsDemo => Version == "demo";
    public static Staff Read(ClaimsPrincipal c) => new(c.Identity!.Name!, c.FindFirst(ClaimTypes.Role)?.Value ?? "",
        c.FindFirst("full_name")?.Value ?? "", c.FindFirst("version")?.Value ?? "", c.FindFirst("emergency")?.Value == "1") { SessionId=Guid.TryParse(c.FindFirst("sid")?.Value,out var sid)?sid:Guid.Empty };

    public ClaimsPrincipal Principal() => new(new ClaimsIdentity(new[]{
        new Claim(ClaimTypes.NameIdentifier,Login),new Claim(ClaimTypes.Name,Login),new Claim(ClaimTypes.Role,Role),new Claim("full_name",Name),
        new Claim("sid",SessionId.ToString()),new Claim("version",Version),new Claim("emergency", Emergency?"1":"0")
    }, "mes"));

}
public sealed record TerminalIdentity(string Browser, string Proof);
