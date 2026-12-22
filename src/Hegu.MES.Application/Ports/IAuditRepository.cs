namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface IAuditRepository
{
    Task<int> LockOperation(string id);
    Task<JsonObject?> FindReceipt(string id);
    Task<bool> Reversed(string id);
    Task<int> Append(string id, string action, string actor, string fullName, string device, string sourceDevice, string wo, string batch, string lot, decimal qty, string note, string hash, string? original, string? receipt = null);
    Task<int> UpdateDescription(string note, string id);
    Task<int> SaveReceipt(string id, string result);
}
