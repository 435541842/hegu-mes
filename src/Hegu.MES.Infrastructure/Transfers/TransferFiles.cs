namespace Hegu.MES.Infrastructure;

using System.Security.Cryptography;
using static TransferStorage;

sealed class TransferFiles : ITransferFiles
{
    public void EnsureAvailable() => Directory.CreateDirectory(Path.GetDirectoryName(FilePath("out"))!);

    public async Task<StoredUpload> Save(Stream content, long length, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        EnsureAvailable();
        var key = Guid.NewGuid().ToString("N") + ".upload";
        var path = FilePath(key);
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, true);
        try
        {
            await using (file)
            {
                await content.CopyToAsync(file, ct);
                if (file.Length != length) throw new Rule("上传文件长度不符，请重新上传");
                file.Position = 0;
                return new(key, Convert.ToHexString(await SHA256.HashDataAsync(file, ct)));
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    public TransferDownload Resolve(string key, string name)
    {
        var path = FilePath(key);
        if (!File.Exists(path)) throw new Rule("文件不可用，请检查共享存储", 410);
        return new(path, name + Path.GetExtension(key));
    }
}
