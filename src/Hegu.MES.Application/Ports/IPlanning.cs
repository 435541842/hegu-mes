namespace Hegu.MES.Application;

public interface IPlanning
{
    Task CreateSale(string sale,string customer,string product,int quantity,DateOnly due);
    Task Cancel(string sale);
    Task Schedule(string wo,string product,int line,DateOnly day,int quantity,string? sale);
    Task Move(string wo,int line,DateOnly day,int previousLine,DateOnly previousDay);
    Task Capacity(int line,DateOnly day,int boxes);
    Task<string[]> Components(string product);
    Task Standards(string product,Dictionary<string,decimal> rates,bool preferred);
}
