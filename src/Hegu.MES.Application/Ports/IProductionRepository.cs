namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface IProductionRepository : Modules.Production.IReportRepository
{
    Task<IndustryProgress?> CheckRoute(string batch,string action,bool replay,string lot,decimal amount);
    Task BindInstructions(string batch);
    Task CheckInstructions(string batch,string device,string action,Staff staff);
    Task RequireRunningLine(string wo);
    Task<JsonObject> LockBatch(string batch, bool concurrentFeed = false);
    Task<JsonObject> LockLine(string wo);
    Task<int> CreateOrder(string wo, string product, int line, int plan);
    Task<JsonObject> LockPlannedOrder(string wo);
    Task<bool> IsLineBusy(int line);
    Task<int> StartOrder(string wo);
    Task<int> StartBatch(string batch, string wo);
    Task<JsonObject> FindBatch(string batch);
    Task<bool> AwaitingConfirmation(string batch);
    Task<bool> MissingIngredient(string batch);
    Task<int> CloseBatch(string batch);
    Task<JsonObject> LockOrder(string wo);
    Task<string> TotalProduced(string wo);
    Task<int> CompleteOrder(string wo);
    Task<int> ClosePartialOrder(string wo, int remaining);
    Task<int> StartChildOrder(string next, string prod, int remaining, string wo);
    Task<int> ChangeVersion(string wo, string prod);
    Task<int> StartNextBatch(string cp, string next,string previous);
    Task<JsonObject> FindNextBatch(string cp);
}
