namespace Hegu.MES.Application;

public interface IEquipment
{
    Task Bind(BindRequest request);
    Task Save(MachineRequest request);
    Task Service(ServiceRequest request,string ticket,string actor);
    Task Repair(RepairRequest request,string action,string ticket,Staff staff);
    Task Stop(StopRequest request,string code,bool ending);
    Task Part(SpareRequest request);
    Task Post(SparePostRequest request);
    Task<int> Output(ShiftOutputRequest request,DateOnly day);
}

// Read-only industrial gateway. Each poll returns a durable observation.
public sealed record MachinePoint(string Machine,string Protocol,string Point);
public interface IMachineReader
{
    Task<Reading> ReadAsync(MachinePoint point,CancellationToken cancellation);
}
