namespace Hegu.MES.Contracts;

public record CrewDay(DateOnly Day,int People);
public record LaneRequest(string Id,string Device,int Line,int Revision,bool? Enabled,string[] Products,
    string Machine,int Start,int End,int Speed,int People,int Required,int Setup,int Clean,CrewDay[] Calendar,string Note,bool UseRoster=false,string[]? RequiredStations=null):IOperationRequest;
public record PublishRequest(string Id,string Device,int Days,string Strategy,string Urgent,string Token,
    bool AcceptWaiting,string Note):IOperationRequest;
