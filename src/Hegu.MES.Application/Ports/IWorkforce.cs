namespace Hegu.MES.Application;

public interface IWorkforce
{
    Task<int> Record(IOperationRequest input,string reason,string operation);
}
