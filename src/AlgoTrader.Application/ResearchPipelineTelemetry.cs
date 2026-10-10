using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace AlgoTrader.Application;

/// <summary>Process-local research telemetry exposed through standard .NET instruments.</summary>
public static class ResearchPipelineTelemetry
{
    private static readonly Meter Meter = new("AlgoTrader.Research", "1.0.0");
    private static readonly Counter<long> Runs = Meter.CreateCounter<long>("algotrader.research.pipeline.runs");
    private static readonly Counter<long> Documents = Meter.CreateCounter<long>("algotrader.research.documents.processed");
    private static readonly Counter<long> Extracted = Meter.CreateCounter<long>("algotrader.research.documents.extracted");
    private static readonly Counter<long> Skipped = Meter.CreateCounter<long>("algotrader.research.documents.skipped");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("algotrader.research.pipeline.duration", "ms");
    private static long _runs, _documents, _extracted, _skipped, _durationTicks;

    public static ActivitySource ActivitySource { get; } = new("AlgoTrader.Research");

    public static void RecordCompleted(string outcome, PipelineRunReport report, TimeSpan duration)
    {
        var tag = new KeyValuePair<string, object?>("outcome", outcome);
        Runs.Add(1, tag);
        Documents.Add(report.Documents, tag);
        Extracted.Add(report.Extracted, tag);
        Skipped.Add(report.Skipped, tag);
        Duration.Record(duration.TotalMilliseconds, tag);
        Interlocked.Increment(ref _runs);
        Interlocked.Add(ref _documents, report.Documents);
        Interlocked.Add(ref _extracted, report.Extracted);
        Interlocked.Add(ref _skipped, report.Skipped);
        Interlocked.Add(ref _durationTicks, duration.Ticks);
    }

    public static ResearchPipelineTelemetrySnapshot GetSnapshot() => new(
        Interlocked.Read(ref _runs),
        Interlocked.Read(ref _documents),
        Interlocked.Read(ref _extracted),
        Interlocked.Read(ref _skipped),
        TimeSpan.FromTicks(Interlocked.Read(ref _durationTicks)).TotalMilliseconds);
}

public sealed record ResearchPipelineTelemetrySnapshot(long Runs, long DocumentsProcessed, long DocumentsExtracted, long DocumentsSkipped, double TotalDurationMilliseconds);
