namespace Hegu.MES.Application.Modules.Quality;

// The repository is scoped to the locked batch. Evidence and its audit event commit together.
internal sealed class InspectionWorkflow(IQuality store, BatchInspection inspection, Func<string, Task> audit)
{
    internal async Task Remedy(string id, string issue, string measure)
    {
        var open = await store.FindIssue("", issue);
        await audit(inspection.Remedy(open, issue, measure));
        await store.AddRemedy(id, issue, measure);
    }

    internal async Task Inspect(string id, string kind, string previous, bool? passed, PatrolReading? reading,
        string note, string photo)
    {
        var open = await store.FindIssue(kind, previous);
        var decision = inspection.Decide(open, kind, previous, passed, reading, note, photo != "");
        await audit(decision.Description);
        await store.AddInspection(id, decision, photo);
        // Rechecks never reactivate old grants. Those require a separate reconciliation.
        if (decision.BlockReservations) await store.BlockReservations();
    }
}
