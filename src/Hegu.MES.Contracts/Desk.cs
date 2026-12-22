namespace Hegu.MES.Contracts;

public sealed record DeskQuery(
    string Kind, string Q, string Status, int? Line, string Zone, DateOnly? From, DateOnly? To,
    decimal? Min, decimal? Max, string Sort, bool Desc, int Page=0);
public sealed record DeskView(string Name, DeskQuery Query, string[] Columns);
public sealed record DeskLayout(string[] Widgets, string[] Links);
public sealed record DeskChange(string Target, int Revision, DeskLayout? Layout, DeskView[] Views);
