namespace Hegu.MES.Application;
using System.Text.Json.Nodes;

public interface IPda
{
    Task<JsonObject> List(Staff actor,string site,string search,int page);
    Task<JsonObject> Manage(Staff actor,PdaChange change);
    Task<string> Activate(PdaActivation body,Guid terminal,int version);
    Task<string> Check(string token,int version,string? login,string browser);
}
