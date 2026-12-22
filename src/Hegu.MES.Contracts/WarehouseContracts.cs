namespace Hegu.MES.Contracts;

public interface IOperationRequest { string Id { get; } string Device { get; } }

public sealed record StageWipRequest(string Id, string Device, string Batch, string Zone) : IOperationRequest;
public sealed record ReleaseWipRequest(string Id, string Device, string Batch, string Lot, int Qty) : IOperationRequest;
public sealed record ReceiveRequest(string Id, string Device, string Material, string Supplier, string Made,
    decimal Qty, string? Lot = null, string? Zone = null) : IOperationRequest;
public sealed record SupplierReturnRequest(string Id, string Device, string Lot, long Revision, decimal Qty,
    string Mode, string Slip, string Note) : IOperationRequest;
public sealed record ReplacementRequest(string Id, string Device, string ReturnId, string Slip, decimal Qty,
    string Made) : IOperationRequest;
public sealed record MoveRequest(string Id, string Device, string Lot, long Revision, string Zone, string Note) : IOperationRequest;
public sealed record CountRequest(string Id, string Device, string Lot, long Revision, decimal? Qty, string? Note = null) : IOperationRequest;
public sealed record ReviewRequest(string Id, string Device, string Lot, string Count, string Decision, string Note) : IOperationRequest;
public sealed record TransferMaterialRequest(string Id, string Device, string Lot, string Batch, string Target,
    decimal Qty, string? Note = null) : IOperationRequest;
