using System.Text.Json.Nodes;
using Hegu.MES.Domain;
using Hegu.MES.Contracts;
using Hegu.MES.SharedKernel;

namespace Hegu.MES.Application.Tests;

public class TransferServiceTests
{
    sealed class Store : ITransferStore, ITransferFiles
    {
        public Task<StoredUpload> Save(Stream content, long length, CancellationToken ct) => throw new NotSupportedException();
        public void EnsureAvailable() => throw new NotSupportedException();
        public TransferDownload Resolve(string key, string name) => throw new NotSupportedException();
        public TransferChange? Saved;
        public int Reads;
        public Task Modify(Staff staff, Guid id, Func<TransferJob, TransferChange> decide, CancellationToken ct)
        {
            Reads++;
            Saved = decide(new(TransferJob.Import, "预检", "待确认", 2, "active"));
            return Task.CompletedTask;
        }
        public Task<JsonObject> Download(Staff staff, Guid id, CancellationToken ct, bool probe, bool apply)
            => Task.FromResult(new JsonObject { ["artifact"]="private", ["kind"]=TransferJob.Import });
        public Task<string> List(Staff staff, bool onsite, Guid? before, Guid? focus, CancellationToken ct)
            => throw new NotSupportedException();
        public Task Create(Staff staff, Guid id, string kind, string format, string? digest, string? source,
            string args, CancellationToken ct) => throw new NotSupportedException();
    }

    static Staff User(string role) => new("test",role,"测试","active",false);
    static readonly TransferControl Confirm = new(" 确认 ", "预检", 2, " 核对 ");

    [Theory]
    [InlineData("admin", false)]
    [InlineData("custom", false)]
    [InlineData("viewer", true)]
    [InlineData("leader", true)]
    [InlineData("warehouse", true)]
    public async Task NeverWriteUnauthorizedImports(string role, bool onsite)
    {
        var store = new Store();
        var service = new TransferService(store, store);
        var denied = await Assert.ThrowsAsync<Rule>(() => service.Change(User(role),Guid.NewGuid(),onsite,Confirm,default));
        Assert.Equal(403,denied.Status);
        Assert.Null(store.Saved);
        await Assert.ThrowsAsync<Rule>(() => service.Download(User(role),onsite,Guid.NewGuid(),default));
    }

    [Fact]
    public async Task ValidateEvenWhenCalledOutsideTheHttpLayer()
    {
        var store = new Store();
        var service = new TransferService(store, store);
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<Rule>(() => service.Change(User("admin"),id,true,Confirm with { Note = null },default));
        Assert.Null(store.Saved);
        await service.Change(User("admin"),id,true,Confirm,default);
        Assert.Equal("核对",store.Saved?.Note);
        Assert.Equal("入账",store.Saved?.Stage);
        await Assert.ThrowsAsync<Rule>(() => service.Permit(User("admin"),id,false,default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(134217729L)]
    public async Task InvalidLengthRejectedBeforeFileAccess(long? length)
    {
        var store = new Store();
        var service = new TransferService(store,store);
        var error = await Assert.ThrowsAsync<Rule>(() => service.Upload(User("admin"),true,Guid.NewGuid(),"sample",
            Stream.Null,length,default));
        Assert.Equal(422,error.Status);
    }

    [Fact]
    public async Task CancellationBeforeDispatchAvoidsStorage()
    {
        var store = new Store();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new TransferService(store, store).Change(User("admin"),Guid.NewGuid(),true,Confirm,new CancellationToken(true)));
        Assert.Equal(0,store.Reads);
    }
}
