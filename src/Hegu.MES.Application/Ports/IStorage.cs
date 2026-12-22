namespace Hegu.MES.Application;

public interface IStorage
{
    Task SetRule(string operation,ReplenishRequest rule);
    Task Dispatch(string id,string channel,Pallet pallet,string destination,decimal qty);
    Task Complete(string operation,string action,string pallet,string task,string destination,decimal qty);
    Task Cancel(string operation,string task);
    Task Configure(BinRequest request,string actor);
    Task CheckAvailable(string lot,string batch,decimal remaining);
    Task<Pallet> Lock(string code,string lot,string batch);
    Task Save(string id,string action,string code,string lot,string batch,string origin,string destination,decimal before,decimal after,decimal? counted);
    Task Review(StockCount pending,string decision,string actor,string operation);
}
