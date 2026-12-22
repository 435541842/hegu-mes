namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface IDispatchRepository
{
    Task Enqueue(string operation, IDomainEvent message);
    Task<bool> Quarantined(string batch);
    Task<int> LockInputs(string batch);
    Task<LotBalance[]> InputBalances(string batch);
    Task<int> StoreBatch(string batch);
    Task<string> Printed(string batch);
    Task<int> Pack(string batch, int n);
    Task<int> Label(int n, string batch);
    Task<string> PassedInspections(string batch);
    Task<int> Release(string batch, int n);
    Task<int> Ship(string id, string batch, int n, string customer, string slip);
    Task<int> IncreaseShipped(string batch, int n);
}
