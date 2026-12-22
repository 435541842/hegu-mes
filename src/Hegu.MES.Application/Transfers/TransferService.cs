namespace Hegu.MES.Application;

using System.Text.Json.Nodes;

public sealed class TransferService(ITransferStore store, ITransferFiles files)
{
    public const int MaxUploadBytes = 128 * 1024 * 1024;

    static string Parameters(JsonObject data)
    {
        var args = data.ToJsonString();
        return args.Length <= 1500 ? args : throw new Rule("筛选条件过长");
    }

    public async Task Upload(Staff staff, bool onsite, Guid id, string name, Stream stream, long? length, CancellationToken ct)
    {
        TransferJob.DemandAccess(staff.Role, onsite, true);
        if (length is not (> 0 and <= MaxUploadBytes)) throw new Rule("请上传 128 MB 以内的 XLSX 文件");
        var args = Parameters(new JsonObject { ["name"] = name });
        var upload = await files.Save(stream, length.Value, ct);
        // If the result of COMMIT is uncertain, only the worker can safely identify orphan files.
        await store.Create(staff, id, TransferJob.Import, "xlsx", upload.Digest, upload.Key, args, ct);
    }

    public Task Export(Staff staff, bool onsite, Guid id, JsonObject data, CancellationToken ct)
    {
        TransferJob.DemandAccess(staff.Role, onsite, false);
        var kind = data.Need("kind");
        var format = data.Need("format");
        ExportPolicy.Check(kind, format, data, staff);
        var args = Parameters(data);
        files.EnsureAvailable();
        return store.Create(staff, id, kind, format, null, null, args, ct);
    }

    public Task<string> List(Staff staff, bool onsite, Guid? before, Guid? focus, CancellationToken ct)
    {
        TransferJob.DemandAccess(staff.Role, onsite, false);
        return store.List(staff, onsite, before, focus, ct);
    }

    public async Task<JsonObject> Permit(Staff staff, Guid id, bool apply, CancellationToken ct)
    {
        TransferJob.DemandAccess(staff.Role, false, false);
        var permit = await store.Download(staff, id, ct, probe: true, apply: apply);
        if (permit.ContainsKey("artifact")) throw AccessProfile.Denied();
        return permit;
    }

    public async Task<TransferDownload> Download(Staff staff, bool onsite, Guid id, CancellationToken ct)
    {
        TransferJob.DemandAccess(staff.Role, onsite, false);
        var result = await store.Download(staff, id, ct);
        var kind = result.Need("kind");
        TransferJob.DemandAccess(staff.Role, onsite, kind == TransferJob.Import);
        return files.Resolve(result.Need("artifact"), kind + "-" + id.ToString("N")[..8]);
    }

    public Task Change(Staff staff, Guid id, bool onsite, TransferControl command, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TransferJob.DemandAccess(staff.Role, onsite, false);
        return store.Modify(staff, id, job =>
        {
            TransferJob.DemandAccess(staff.Role, onsite, job.Kind == TransferJob.Import);
            return job.Decide(command.Op.Trim(), command.Stage.Trim(), command.Attempt, command.Note, staff.Version);
        }, ct);
    }
}
