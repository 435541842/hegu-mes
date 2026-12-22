namespace Hegu.MES.Application;

public interface IScheduling
{
    Task Configure(ScheduleLine line,string operation);
    Task<(int Revision,int Count)> Publish(PublishRequest request);
}
