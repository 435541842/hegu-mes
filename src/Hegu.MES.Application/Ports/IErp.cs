namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface IErp
{
    Task<JsonObject> Change(Staff staff,ErpClientChange change);
    Task<JsonObject> Monitor(Staff staff,string client,string status,string query,int page,CancellationToken ct);
    Task<JsonObject> Retry(Staff staff,ErpRetry request);
    Task<JsonObject> Submit(string code,string bearer,ErpSubmission request);
    Task<JsonObject> Claim(string code,string bearer);
    Task<JsonObject> Confirm(string code,string bearer,ErpAck receipt);
}
