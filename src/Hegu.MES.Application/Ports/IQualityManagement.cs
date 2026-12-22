namespace Hegu.MES.Application;

public interface IQualityManagement
{
    Task Publish(QualitySpecRequest request,SamplingPlan plan);
    Task<(SampleVerdict Result,string Issue)> Inspect(SamplingRequest request,string issue);
    Task Resolve(ResolutionRequest request,string action,string actor,DateOnly? due);
    Task DisposeSample(SampleDisposalRequest request);
    Task Gate(string action,string batch,string lot,string verdict);
    Task CheckDirectReceipt(string material,string lot);
}
