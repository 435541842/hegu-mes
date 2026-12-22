namespace Hegu.MES.Application;

public sealed record LotLedger(DateTimeOffset AsOf, string Material, string Name, string Unit, string Zone,
    LotBalance Balance, LedgerEntry[] Entries, string? Next = null);
public sealed record LedgerEntry(string Id, DateTimeOffset At, string Action, string? Batch, string Actor,
    string Device, decimal Qty, decimal Warehouse, decimal Line, decimal Consumed, string Note);
