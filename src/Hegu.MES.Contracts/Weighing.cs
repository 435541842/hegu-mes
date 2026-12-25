namespace Hegu.MES.Contracts;

using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WeighingInput(string Stamp,string Unit,string Gross,string Tare,int Cases,
    string Machine="",Guid? Sample=null);

public sealed record WeighingQuery(string Batch,string Lot,string Device,WeighingInput? Reading=null);

public sealed record MeasurePolicyRequest(Guid Id,string Factory,string Material,int Revision,
    string Tolerance,string Note,string Piece="",int Count=0);
