namespace AlgoTrader.Domain;

public sealed class SecSourceOptions
{
    public string ContactUserAgent { get; set; } = "";
    public int MaximumReports { get; set; } = 3;
}
