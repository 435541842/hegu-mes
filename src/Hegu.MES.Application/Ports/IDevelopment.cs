namespace Hegu.MES.Application;

public interface IDevelopment
{
    Task SaveFacts(FoodFactsRequest request,Nutrition facts);
    Task<(int Version,FormulaEstimate Estimate)> Create(DesignRequest request);
    Task<string> Advance(DesignActionRequest request,string action,string actor);
    Task EnsureAvailable(string product);
    Task CheckBatch(string batch);
    Task ReserveCode(string product);
}
