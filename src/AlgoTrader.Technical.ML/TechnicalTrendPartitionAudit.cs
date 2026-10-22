namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendPartitionAudit(string Phase, int Rows, int Dates, int[] ClassSupport,
    string[] MissingClasses, DateTimeOffset? Start, DateTimeOffset? End, DateTimeOffset? KnowledgeThrough,
    double HorizonDateBlocks)
{
    public static TechnicalTrendPartitionAudit Create(string phase, TechnicalMlRow[] rows, TechnicalTrendProtocol protocol)
    {
        protocol.Validate();
        var counts = Enumerable.Range(0, protocol.ClassNames.Count)
            .Select(label => rows.Count(row => protocol.ClassifyValidated(row.ForwardReturn!.Value) == label)).ToArray();
        var dates = rows.Select(row => row.AsOf.UtcDateTime.Date).Distinct().Count();
        return new(phase, rows.Length, dates, counts,
            protocol.ClassNames.Where((_, index) => counts[index] == 0).ToArray(),
            rows.Select(row => (DateTimeOffset?)row.AsOf).Min(), rows.Select(row => (DateTimeOffset?)row.AsOf).Max(),
            rows.Select(row => row.LabelEndAt).Max(), dates / (double)protocol.HorizonSessions);
    }
}
