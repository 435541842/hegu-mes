namespace Hegu.MES.Contracts;

public sealed record ApiResponse<T>(bool Success, string Code, string? Error, T? Data, string TraceId,
    IReadOnlyDictionary<string, string[]>? Fields = null);

public sealed record SessionResponse(bool Demo, bool ApiDocs, bool Onsite, string[] Management, string? User,
    string? DisplayName, string? RoleKey, string? Role, bool? Emergency, bool? Simulation,
    IReadOnlyDictionary<string, string> Roles,string FactoryCode="MAIN",string FactoryName="禾谷食品一厂",string? OfflineScope=null, bool Sso=false, bool SsoPending=false);

public sealed record LoginRequest(string Login, string? Password = null, string? Code = null, bool Sso = false);
public sealed record LoginResponse(string User, string Role);
public sealed record ExportRequest(string Id, string Kind, string Format, string? From = null, string? To = null, int? Line = null);
public sealed record TransferControl(string Op, string Stage, int? Attempt, string? Note = null);
public sealed record TransferReceipt(Guid Id);

public record BatchRequest(string Id, string Device, string Batch, decimal Qty, string? Terminal = null, string? Note = null) : IOperationRequest;
public sealed record FeedRequest(string Id, string Device, string Batch, decimal Qty, string Lot, string? Terminal = null, string? Note = null, WeighingInput? Weighing = null)
    : BatchRequest(Id, Device, Batch, Qty, Terminal, Note);
public sealed record OfflineScanRequest(string Id, string Device, string Batch, decimal Qty, string Grant, string Occurred,
    string Terminal, string? Note = null) : BatchRequest(Id, Device, Batch, Qty, Terminal, Note);
public sealed record ReportRequest(string Id, string Device, string Batch, decimal Qty, string? Terminal = null, string? Note = null,
    string? Grant = null, string? Occurred = null, decimal? Scrap = null, decimal? Loose = null) : BatchRequest(Id, Device, Batch, Qty, Terminal, Note);
public sealed record ShipmentRequest(string Id, string Device, string Batch, decimal Qty, string Customer,
    string? Terminal = null, string? Note = null, string? Sale = null, string? Exchange = null) : BatchRequest(Id, Device, Batch, Qty, Terminal, Note);
