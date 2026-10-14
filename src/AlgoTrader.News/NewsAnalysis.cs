namespace AlgoTrader.News;

public sealed record NewsAnalysis(string[] EventIds, string[] DocumentVersionIds, NewsFinding[] Findings, NewsPassage[] Passages, string ModelVersion, string[] Warnings)
{
    public NewsAgentOptions? Options
    {
        get; init;
    }
    public string? SelectorVersion
    {
        get; init;
    }
    public NewsSourceGroup[] SourceGroups { get; init; } = [];
    public string PassageOffsetConvention => "UTF-16-code-units";
}
