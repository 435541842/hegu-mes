namespace Hegu.MES.Application;

public sealed record StoredUpload(string Key, string Digest);
public sealed record TransferDownload(string Path, string Name);

public interface ITransferFiles
{
    Task<StoredUpload> Save(Stream content, long length, CancellationToken ct);
    void EnsureAvailable();
    TransferDownload Resolve(string key, string name);
}
