namespace Hegu.MES.Contracts;

public sealed record PdaChange(string Site,string Code,string Action,string? Name,int Minimum,int Revision,string Reason);
public sealed record PdaActivation(string Code,string Model);
