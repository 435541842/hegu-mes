using System.Text.Json.Nodes;

static class Transfers
{
    static Staff User(HttpContext c, AccessGate gate, bool import = false)
    {
        var staff = Staff.Read(c.User);
        TransferJob.DemandAccess(staff.Role, gate.OnSite(c), import);
        return staff;
    }
    static Guid Id(string s) => Guid.TryParseExact(s, "D", out var id) ? id : throw new Rule("无效任务编号");
    public static void Map(RouteGroupBuilder api, AccessGate gate, TransferService queue)
    {
        var exports = new ExportValidator();
        var controls = new ControlValidator();
        api.MapPost("/transfers/upload", async (HttpContext c) =>
        {
            var staff = User(c, gate, true);
            var id = Id(c.Request.Query["id"].ToString());
            var limit = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = TransferService.MaxUploadBytes;
            await queue.Upload(staff, gate.OnSite(c), id, c.Request.Query["name"].ToString(),
                c.Request.Body, c.Request.ContentLength, c.RequestAborted);
            return Results.Json(new TransferReceipt(id));
        }).Produces<TransferReceipt>().RequireAuthorization();
        api.MapPost("/transfers/export", async (HttpContext c, JsonObject body) =>
        {
            var staff = User(c, gate);
            exports.Check(Input.Read<ExportRequest>(body, "line"));
            var id = Id(body.Need("id"));
            await queue.Export(staff, gate.OnSite(c), id, body, c.RequestAborted);
            return Results.Json(new TransferReceipt(id));
        }).Accepts<ExportRequest>("application/json").Produces<TransferReceipt>().RequireAuthorization();
        api.MapGet("/transfers", async (HttpContext c) =>
        {
            var staff = User(c, gate);
            var before = c.Request.Query["before"].ToString();
            var focus = c.Request.Query["focus"].ToString();
            var data = await queue.List(staff, gate.OnSite(c), before == "" ? null : Id(before),
                focus == "" ? null : Id(focus), c.RequestAborted);
            return new ApiProtocol.Projection(data);
        }).RequireAuthorization();
        api.MapPost("/transfers/{key}/permit",async (string key,HttpContext c,bool? apply)=>{
            var result=await queue.Permit(User(c,gate), Id(key), apply==true, c.RequestAborted);
            return Results.Json(result);
        }).RequireAuthorization();
        api.MapGet("/transfers/{key}/file", async (string key, HttpContext c) =>
        {
            var staff = User(c, gate);
            var t = await queue.Download(staff, gate.OnSite(c), Id(key), c.RequestAborted);
            return Results.File(t.Path, "application/octet-stream", t.Name, enableRangeProcessing: true);
        }).RequireAuthorization();
        api.MapPost("/transfers/{key}/control", async (string key, HttpContext c, TransferControl body) =>
        {
            var staff = User(c, gate);
            await queue.Change(staff, Id(key), gate.OnSite(c), controls.Check(body), c.RequestAborted);
            return Results.Ok(new { ok = true });
        }).RequireAuthorization();
    }
}
