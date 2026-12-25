namespace Hegu.MES.Application;

using System.Text.Json.Nodes;

public interface IUnitOfWork
{
    Task<JsonObject> Execute(Staff staff, TerminalIdentity terminal, string action, JsonObject body, Func<ICommandSession, Task<JsonObject>> handle);
}
public interface ICommandSession
{
    string? AuthorizedRole => null;
    IAuditRepository Audit { get; }
    IProductionRepository Production { get; }
    ICatalogRepository Catalog { get; }
    IStockRepository Stock { get; }
    IDispatchRepository Dispatch { get; }
    IIdentity Identity { get; }
    IOperations Support { get; }
    IPlanning Planning { get; }
    IOverview Overview { get; }
    IWorkforce Workforce { get; }
    IScheduling Scheduling { get; }
    IDevelopment Development { get; }
    IQualityManagement Qms { get; }
    IEquipment Equipment { get; }
    IStorage Storage { get; }
    ISales Sales { get; }
    IGroup Group { get; }
    IEnergy Energy { get; }
    IFinance Finance { get; }
    IPurchasing Purchasing { get; }
    IIntermediateStock Intermediate { get; }
    IInventory Inventory { get; }
    IPrinting Printing { get; }
    IQuality Quality(string batch);
}
public interface IIdentity
{
    Task<bool> SupervisorEnabled();
    Task Available(int line, string device);
    Task Fault(Staff staff, JsonObject p, bool restore);
    Task<string> ScanTrial(Staff staff, JsonObject p, JsonObject response, bool finish);
}
public interface IOperations
{
    Task<string> Policy(JsonObject p);
    Task<string> Priority(JsonObject p, string lot);
    Task<string> Update(JsonObject p, string action, string actor, string role);
    Task<(string, int)> Recall(JsonObject p, string action, JsonObject batch, string actor, string id, Func<string, int, Task> record);
    Task<(string Device, string Lot, decimal Quantity)> Undo(JsonObject b, JsonObject p);
    Task<string> Configure(Staff staff, JsonObject p);
    Task<string> Record(Staff staff, JsonObject p, bool accept);
    Task<JsonObject> Import(Staff staff, JsonObject p);
}
public sealed class DuplicateCode() : Rule("编码已存在", 409);
