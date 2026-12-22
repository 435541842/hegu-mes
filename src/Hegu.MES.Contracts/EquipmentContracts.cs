namespace Hegu.MES.Contracts;

public sealed record MachineRequest(string Id,string Device,string Machine,string Name,int Line,string Model,
    string Owner,string Unit,decimal Ideal,int InspectDays,int MaintainDays,string Instructions,string Protocol,
    string? Point,bool? Enabled,int Revision,string Note,decimal? LossRate=null,string? Checklist=null,
    string? SerialNo=null,DateOnly? Commissioned=null,DateOnly? Warranty=null,bool? Retired=null):IOperationRequest;
public sealed record ServiceRequest(string Id,string Device,string Machine,string Kind,string Result,int Revision,string Note,string[]? Findings=null):IOperationRequest;
public sealed record RepairRequest(string Id,string Device,string Machine,string Note,string? Ticket=null,
    int Revision=0,string? Assignee=null,string? Decision=null,bool Stopped=false,
    long? Andon=null,int? AndonRevision=null,string? Priority=null,int? Minutes=null,decimal? Hourly=null,decimal? External=null):IOperationRequest;
public sealed record StopRequest(string Id,string Device,string Machine,string Note,
    string? Stop=null,string? Reason=null,string? Started=null,string? Ended=null):IOperationRequest;
public sealed record SpareRequest(string Id,string Device,string Part,string Name,string Unit,int? Minimum,int Revision,string Note,decimal? UnitCost=null):IOperationRequest;
public sealed record SparePostRequest(string Id,string Device,string Part,string Kind,int Qty,string Voucher,string Note,
    string? Ticket=null):IOperationRequest;
public sealed record ShiftOutputRequest(string Id,string Device,string Machine,string Day,string Shift,string Starts,string Ends,
    decimal Ideal,string Source,int? Total,int? Rejects,int Revision,string Note):IOperationRequest;
