namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface IGroup
{
    Task<JsonObject> Execute(string action,IOperationRequest input,Staff staff,DateOnly? day);
}
