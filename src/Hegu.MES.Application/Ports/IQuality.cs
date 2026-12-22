namespace Hegu.MES.Application;

public interface IQuality
{
    Task CheckStep(string action);
    Task<OpenIssue?> FindIssue(string kind, string id);
    Task AddRemedy(string id, string issue, string measure);
    Task AddInspection(string id, InspectionDecision decision, string photo);
    Task BlockReservations();
}
