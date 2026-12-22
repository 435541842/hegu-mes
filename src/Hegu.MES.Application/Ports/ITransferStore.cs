namespace Hegu.MES.Application;

using System.Text.Json.Nodes;

public interface ITransferStore
{
    Task Create(Staff staff, Guid id, string kind, string format, string? digest, string? source,
        string args, CancellationToken ct);
    Task<string> List(Staff staff, bool onsite, Guid? before, Guid? focus, CancellationToken ct);
    Task<JsonObject> Download(Staff staff, Guid id, CancellationToken ct, bool probe = false, bool apply = false);

    // Load the owner's active task and recheck authorization in the same transaction
    // as the conditional update. Do not invoke the callback on an unauthorized row.
    Task Modify(Staff staff, Guid id, Func<TransferJob, TransferChange> decide, CancellationToken ct);
}
