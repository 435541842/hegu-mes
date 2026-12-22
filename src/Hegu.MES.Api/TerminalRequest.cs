static class TerminalRequest
{
    public const string Cookie = "hegu_station";
    public static string Proof(HttpContext c) => Terminals.Hash(c.Request.Cookies[Cookie] ?? "");
    public static string Browser(HttpContext c) => c.Request.Headers["X-Terminal"].ToString();
}
