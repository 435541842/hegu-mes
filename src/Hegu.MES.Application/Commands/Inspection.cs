namespace Hegu.MES.Application;

using Modules.Quality;

sealed partial class CommandExecution
{
    async Task Inspection()
    {
        async Task Evidence(string message)
        {
            note = message; qty = 0;
            await Event(); logged = true;
        }
        var workflow = new InspectionWorkflow(store.Quality(batch), new BatchInspection(batch, b.Str("state")), Evidence);
        if (action == "remedy")
        {
            await workflow.Remedy(id, p.Need("issue"), p.Need("note"));
            return;
        }

        bool Result(string key) => p.Str(key).ToLowerInvariant() switch
        {
            "true" => true,
            "false" => false,
            _ => throw new Rule("请明确选择各项检查结果")
        };
        var kind = p.Need("kind");
        var previous = action == "recheck" ? p.Need("issue") : "";
        PatrolReading? reading = kind == "巡检"
            ? new(Result("metal"), Result("seal"), Result("weightOk"), p.Num("grams")) : null;
        await workflow.Inspect(id, kind, previous, reading == null ? Result("passed") : null,
            reading, p.Str("note"), p.Str("photo"));
    }
}
