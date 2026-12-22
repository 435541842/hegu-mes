using Microsoft.OpenApi;
using Scalar.AspNetCore;

static class ApiDocs
{
    static readonly Dictionary<string, string> Titles = new()
    {
        ["session"] = "当前会话与入口",
        ["login"] = "登录",
        ["logout"] = "退出登录",
        ["accounts"] = "维护账号",
        ["terminal"] = "绑定或解除终端",
        ["access-log"] = "登录审计",
        ["recalls"] = "召回进度",
        ["operations"] = "运行状态与迁移记录",
        ["state"] = "终端工作区",
        ["offline/closed"] = "核实本机已关闭的离线授权",
        ["catalog"] = "分页查询档案",
        ["management"] = "管理报表",
        ["andon"] = "安灯呼叫与现场协同",
        ["production-board"] = "现场指挥中心",
        ["production-day"] = "生产日与班次",
        ["corrections/{batch}"] = "批次纠偏",
        ["incidents"] = "现场异常",
        ["events"] = "操作流水",
        ["trace/{code}"] = "批次追溯",
        ["photos/{id}"] = "质检照片",
        ["business-preview"] = "预览业务导入",
        ["actions/{action}"] = "通用业务指令",
        ["transfers"] = "任务列表",
        ["transfers/upload"] = "上传 XLSX",
        ["transfers/export"] = "创建导出",
        ["transfers/{key}/file"] = "下载文件",
        ["transfers/{key}/control"] = "确认、取消或重试任务"
    };

    public static void Register(IServiceCollection services)
    {
        services.AddOpenApi("v1", options =>
        {
            options.ShouldInclude = d => d.RelativePath?.StartsWith("api/v1/") == true;
            options.AddDocumentTransformer((doc, _, _) =>
            {
                doc.Info.Title = "禾谷 MES 接口";
                doc.Info.Version = MesRelease.Version;
                doc.Info.Description = "使用当前入口的登录 Cookie。写入需 X-Mes 为 1。生产指令须在厂内执行，使用原终端及唯一操作号，重试必须保持原请求不变。默认返回原业务数据，X-Mes-Envelope 为 1 时 JSON 成功结果放在 data 下。失败包含 success、code、error、fields 和 traceId。文件与照片直接返回二进制。";
                return Task.CompletedTask;
            });
            options.AddOperationTransformer(async (op, ctx, ct) =>
            {
                var path = ctx.Description.RelativePath!["api/v1/".Length..].Split('?')[0];
                if (Titles.TryGetValue(path, out var title)) op.Summary = title;
                void Parameter(string name, string text, bool required = false, ParameterLocation location = ParameterLocation.Header)
                {
                    op.Parameters ??= [];
                    op.Parameters.Add(new OpenApiParameter
                    {
                        Name = name,
                        In = location,
                        Required = required,
                        Description = text,
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                    });
                }
                if (ctx.Description.HttpMethod == "POST") Parameter("X-Mes", "固定值 1", true);
                Parameter("X-Mes-Envelope", "填 1 启用统一 JSON 返回");
                Parameter("X-Expected-User", "登录账号，防止浏览器切换账号后误操作");
                if (path.StartsWith("actions/") || path is "state" or "terminal" or "offline/closed") Parameter("X-Terminal", "本机终端标识");
                if (path == "transfers/upload")
                {
                    Parameter("id", "任务 UUID", true, ParameterLocation.Query);
                    Parameter("name", "原文件名", false, ParameterLocation.Query);
                    op.Description = "请求体为原始 XLSX 二进制数据，最大 128 MB。";
                    op.RequestBody = new OpenApiRequestBody
                    {
                        Required = true,
                        Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"] = new OpenApiMediaType
                            { Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" } }
                        }
                    };
                }
                if (path == "state") Parameter("X-Mes-Since", "工作区上次返回的版本串");
                if (path is "management" or "catalog" or "events" or "state" or "transfers")
                {
                    string[] keys = path switch
                    {
                        "management" => ["from", "to"],
                        "catalog" => ["kind", "page", "q", "tab", "zone"],
                        "events" => ["before", "q", "size", "action"],
                        "state" => ["compact"],
                        _ => ["before"]
                    };
                    foreach (var key in keys) Parameter(key, key, key is "from" or "to" or "kind" or "page", ParameterLocation.Query);
                }
                // Minimal API infers JsonObject from the handler even with Accepts<T>.
                // Use the concrete wire contract while retaining the unmodified body for hashing.
                var requestType = ctx.Description.ActionDescriptor.EndpointMetadata
                    .OfType<Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata>().LastOrDefault()?.RequestType;
                if (requestType?.Assembly == typeof(BatchRequest).Assembly && op.RequestBody?.Content is { } content)
                {
                    var schema = await ctx.GetOrCreateSchemaAsync(requestType, null, ct);
                    if (ctx.Document!.Components?.Schemas?.ContainsKey(requestType.Name) != true)
                        ctx.Document.AddComponent(requestType.Name, schema);
                    content["application/json"] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(requestType.Name, ctx.Document) };
                }
                op.Responses ??= new OpenApiResponses();
                if (!op.Responses.ContainsKey("200"))
                {
                    var mime = path switch { "photos/{id}" => "image/jpeg", "transfers/{key}/file" => "application/octet-stream", _ => "application/json" };
                    op.Responses.Add("200", new OpenApiResponse
                    {
                        Description = "操作成功",
                        Content = new Dictionary<string, OpenApiMediaType>
                        {
                            [mime] = new OpenApiMediaType
                            {
                                Schema = mime == "application/json" ? new OpenApiSchema() : new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" }
                            }
                        }
                    });
                }
            });
        });
    }

    public static void Map(WebApplication app, AccessGate gate)
    {
        // Scalar maps its embedded JavaScript separately from the page endpoint.
        // Protect the whole path after cookie authentication, including those resources.
        app.Use(async (c, next) =>
        {
            if (c.Request.Path.StartsWithSegments("/docs") || c.Request.Path.StartsWithSegments("/openapi"))
            {
                if (c.User.Identity?.IsAuthenticated != true) { c.Response.StatusCode = 401; return; }
                if (!gate.OnSite(c) || !c.User.IsInRole("admin")) { c.Response.StatusCode = 403; return; }
                c.Response.OnStarting(() =>
                {
                    c.Response.Headers.CacheControl = "no-store";
                    return Task.CompletedTask;
                });
            }
            await next();
        });
        app.MapOpenApi("/openapi/{documentName}.json").RequireAuthorization();
        app.MapScalarApiReference("/docs", o => o.WithTitle("禾谷 MES 接口文档")
            .WithOpenApiRoutePattern("/openapi/{documentName}.json")
            .DisableDefaultFonts().DisableAgent().HideClientButton().HideTestRequestButton())
            .RequireAuthorization();
    }
}
