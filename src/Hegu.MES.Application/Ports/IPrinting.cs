namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface IPrinting
{
    Task ValidateLine(int line, string[] devices, string printer, string backup);
    Task<string> Save(JsonObject p);
    Task Queue(string batch, string id, int count, string? origin = null, string? avoid = null);
    Task<string> Trial(Staff staff, JsonObject p, JsonObject result, bool finish);
    Task<string> Process(JsonObject p, string action);
}
