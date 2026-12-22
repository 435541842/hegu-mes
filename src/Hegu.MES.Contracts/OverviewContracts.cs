namespace Hegu.MES.Contracts;

public record OverviewRuleRequest(string Id,string Device,int Line,string Metric,int Revision,
    bool? Enabled,decimal? Threshold,string Note):IOperationRequest;
public record OverviewActionRequest(string Id,string Device,int Line,string Metric,int Revision,
    DateOnly Day,int RuleVersion,decimal? Observed,string Decision,string Note):IOperationRequest;
