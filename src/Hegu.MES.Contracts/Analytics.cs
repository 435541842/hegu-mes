namespace Hegu.MES.Contracts;

public sealed record ReportDesign(string Name, DeskQuery Query, string Rows, string Columns,
    string Metric, string Chart, string Frequency, int Hour);
public sealed record ReportEdit(Guid? Id, int Revision, ReportDesign? Design, bool Delete=false);
public sealed record ReportDelivery(Guid Id);
