namespace Hegu.MES.Domain;

// Weight by planned machine seconds. Never average already rounded percentages.
public sealed record BoardEfficiency(decimal? Percent, int Samples, bool Abnormal)
{
    public static BoardEfficiency From(IEnumerable<(decimal Planned, decimal Lost, decimal Ideal, int Total, int Rejects)> shifts)
    {
        decimal planned = 0, good = 0;
        int count = 0;
        bool invalid = false, abnormal = false;
        foreach (var s in shifts)
        {
            var efficiency = Effectiveness.Calculate(s.Planned, s.Lost, s.Ideal, s.Total, s.Rejects);
            invalid |= efficiency.Oee == null;
            abnormal |= efficiency.Abnormal;
            planned += s.Planned;
            good += (s.Total - s.Rejects) * s.Ideal;
            count++;
        }
        return new(invalid || planned == 0 ? null : decimal.Round(100 * good / planned, 2, MidpointRounding.AwayFromZero),
            count, abnormal);
    }
}
