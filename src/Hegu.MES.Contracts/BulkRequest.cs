namespace Hegu.MES.Contracts;

using System.Text.Json.Serialization;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BulkRequest(Guid Id,string Factory,string Source,int Revision,string Action,string Note,
    string Vessel="",string Destination="",string Batch="",decimal Kg=0,int Minutes=0,Guid? Request=null);
