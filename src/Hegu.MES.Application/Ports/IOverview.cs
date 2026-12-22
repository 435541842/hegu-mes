namespace Hegu.MES.Application;

public interface IOverview
{
    Task<int> Record(IOperationRequest input,string id,Staff staff);
}
