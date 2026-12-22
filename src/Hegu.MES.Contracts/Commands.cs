namespace Hegu.MES.Contracts;

public sealed record ScanMaterial(string Batch, string Lot, string Device, int Units);
public sealed record AllocationReceipt(decimal Remaining);
public sealed record ReleaseBatch(string Batch, int Sample);
public sealed record ShipBatch(string Batch, int Quantity, string Customer, string Slip);
public sealed record ProductionReport(string Id, string Batch, int Units, bool Confirmed,
    string Device, decimal? Scrap, decimal? Loose, DateTimeOffset? Occurred);
