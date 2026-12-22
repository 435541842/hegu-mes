namespace Hegu.MES.Application;

using System.Text.Json.Nodes;

public interface ICommandInputs
{
    IOperationRequest? Parse(string action, JsonObject body);
}

public sealed class CommandService(IUnitOfWork unit, ICommandInputs inputs)
{
    public async Task<JsonObject> Execute(Staff staff, TerminalIdentity terminal, string action, JsonObject body)
    {
        var result = await unit.Execute(staff, terminal, action, body,
            session => new CommandExecution(session, staff, inputs).Run(action, body));
        if (action == "sync" && result["syncReview"] != null) throw new Rule(result.Str("syncReview"));
        return result;
    }
}
