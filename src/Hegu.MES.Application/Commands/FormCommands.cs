namespace Hegu.MES.Application;

public sealed record FormEdit(string Code,string Op,int Revision,string Note,ExtensionForm? Design=null,int Version=0);
public sealed record FormTrial(ExtensionForm Design, Dictionary<string,string> Values);
public sealed record FormEntry(string Code,int Version,Guid Id,string? Reference,Dictionary<string,string> Values);

