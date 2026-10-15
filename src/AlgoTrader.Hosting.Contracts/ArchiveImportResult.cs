namespace AlgoTrader.HostV6;

public sealed record ArchiveImportResult(int Days, int Imported, int Skipped, string[] Errors, string? RunId = null,
    ArchiveDayProgress[]? Progress = null, string RetrievalStatus = "complete", string UsabilityStatus = "complete")
{
    public bool HasMore => Progress?.Any(day => !day.Complete) == true;
}
