using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ResearchBaselinePersistenceTests
{
    [Test]
    public async Task Run_DatasetAndModelReport_RestartPreservesExperimentAndRejectsDatasetMutation()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ResearchBaselinePersistenceTests));
        var catalogs = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalogs.InitializeAsync(CancellationToken.None);
        await catalogs.SaveAsync(new("catalog", [new("instrument", "ETF", "ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF")],
            [new("INDEX", "Index")], [new("instrument", "provider", "ETF", new(2020, 1, 1))],
            [new("INDEX", "instrument", true, "Approximation", new(2020, 1, 1))],
            [new("default", "INDEX", new(2020, 1, 1))]), CancellationToken.None);
        var first = new DateOnly(2020, 1, 1);
        var points = Enumerable.Range(0, 100).Select(index => new ResearchSessionPoint(first.AddDays(index),
            new(first.AddDays(index).ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero),
            100 * Math.Exp(index * 0.001 - 0.2 * (index / 12)))).ToArray();
        var series = new ResearchBaselineSeries("INDEX", "instrument", "catalog", "US_ETF", new string('a', 64), points);
        var protocol = new ResearchBaselineProtocol(LookbackSessions: 5, MinimumTrainingRows: 10, MinimumClassRows: 1, Epochs: 10);
        var dataset = ResearchBaselineDatasetBuilder.Build(series, protocol);
        var datasets = new SqliteTrainingDatasetStore(database.ConnectionString);
        await datasets.InitializeAsync(CancellationToken.None);
        await datasets.SaveAsync(dataset, CancellationToken.None);

        var report = ResearchBaselineExperiment.Run([series], [new("test", points[60].DecisionAtUtc, points[80].DecisionAtUtc)],
            protocol, points[^1].DecisionAtUtc);
        var json = JsonSerializer.Serialize(report);
        await new SqliteDiscoveryRunStore(database.ConnectionString).SaveAsync(report.Id, points[^1].DecisionAtUtc, json, CancellationToken.None);
        var reloaded = await new SqliteDiscoveryRunStore(database.ConnectionString).ReadAsync(report.Id, CancellationToken.None);
        var frozen = await new SqliteTrainingDatasetStore(database.ConnectionString).GetAsync(dataset.Id, CancellationToken.None);

        Assert.That(reloaded, Is.EqualTo(json));
        Assert.That(JsonSerializer.Serialize(frozen), Is.EqualTo(JsonSerializer.Serialize(dataset)));
        Assert.That(JsonSerializer.Deserialize<ResearchBaselineReport>(reloaded!)!.Models[0].Coefficients,
            Is.EqualTo(report.Models[0].Coefficients));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await datasets.SaveAsync(dataset with
        {
            Observations = dataset.Observations.Select(row => row with { Values = [99, 99, 99, 99] }).ToArray()
        }, CancellationToken.None));
    }
}
