namespace Hegu.MES.Contracts;

public record EmployeeRequest(string Id,string Device,string Employee,string Name,Guid Unit,string Post,
    DateOnly Joined,bool? Enabled,string? Login,int Revision,string Note):IOperationRequest;
public record SkillRequest(string Id,string Device,string Employee,int Line,string Station,string Grade,
    DateOnly ValidFrom,DateOnly ValidTo,string Evidence,bool? Enabled,int Revision,string Note):IOperationRequest;
public record RosterRequest(string Id,string Device,string Employee,DateOnly Day,string Shift,int Line,
    string Station,string Team,bool Cancel,int Revision,string Note):IOperationRequest;
public record TimeRequest(string Id,string Device,string Employee,DateOnly Day,string Shift,string Status,
    string? Arrival,string? Departure,int BreakMinutes,int Revision,string Note):IOperationRequest;
public record RateRequest(string Id,string Device,string Employee,DateOnly Effective,string Mode,decimal? Hourly,
    decimal? Piece,int Revision,string Note):IOperationRequest;
public record PayRequest(string Id,string Device,DateOnly From,DateOnly To,string Token,int Revision,string Note):IOperationRequest;
public record PayExportRequest(string Id,string Device,string Statement,string Note):IOperationRequest;
