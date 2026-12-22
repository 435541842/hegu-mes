namespace Hegu.MES.Application;

public interface IFinance
{
    Task LinkEnergy(DateOnly period,EnergyPostRequest input,string actor);
    Task Pool(DateOnly period,CostPoolRequest input,string actor,string reason);
    Task Journal(string id,DateOnly period,int revision,string reviewed,string run,string voucher,bool reopen,string actor,string reason);
    Task<string?> Post(string id,string po,long statement,long revision,string kind,decimal amount,string reference,DateOnly booked,DateOnly? due,string actor,string note);
    Task SetCost(string kind,string target,int revision,decimal price,decimal labor,decimal overhead,string actor,string note);
    Task<int> Calculate(string code,string actor,string note);
}
