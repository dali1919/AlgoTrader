using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class AdjustmentVintagePersistenceCertificationTests
{
    [TestCase("hash")]
    [TestCase("version")]
    [TestCase("dates")]
    [TestCase("without-adjusted-price")]
    public async Task UpsertAsync_InvalidVintage_RejectsWholeBatchBeforeCanonicalOrJournalWrite(string defect)
    {
        await using var database = SqliteTestDatabase.Create(nameof(AdjustmentVintagePersistenceCertificationTests));
        await BootstrapAsync(database);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var bar = Bar();
        var invalid = defect switch
        {
            "hash" => bar with { AdjustmentVintage = bar.AdjustmentVintage! with { ContentSha256 = "bad" } },
            "version" => bar with { AdjustmentVintage = bar.AdjustmentVintage! with { VersionId = " " } },
            "dates" => bar with { AdjustmentVintage = bar.AdjustmentVintage! with { CapturedAtUtc = bar.TimestampUtc.AddDays(-1) } },
            _ => bar with { AdjustedClose = null, AdjustedCloseBasis = null }
        };

        Assert.ThrowsAsync<ArgumentException>(async () => await repository.UpsertAsync([bar with { Symbol = "PEER" }, invalid], CancellationToken.None));

        Assert.That(await repository.ReadRevisionsAsync("PEER", DateTimeOffset.MaxValue, CancellationToken.None), Is.Empty);
        Assert.That(await repository.ReadAsync("PEER", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 10, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task UpsertAsync_NewFactorVintageWithSameQuote_RetainsDistinctSourceRevisionAndNativeProvenance()
    {
        await using var database = SqliteTestDatabase.Create(nameof(AdjustmentVintagePersistenceCertificationTests));
        await BootstrapAsync(database);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var bar = Bar();

        await repository.UpsertAsync([bar], CancellationToken.None);
        await repository.UpsertAsync([bar with { AdjustmentVintage = bar.AdjustmentVintage! with { VersionId = "factor-v2" } }], CancellationToken.None);
        var rows = await repository.ReadNativeObservationsAsync("SPY", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, "HistoricalReconstruction", CancellationToken.None);

        Assert.That(rows.Select(row => row.AdjustmentVintage!.VersionId), Is.EquivalentTo(new[] { "factor-v1", "factor-v2" }));
        Assert.That(rows.Select(row => row.ContentHash).Distinct().Count(), Is.EqualTo(2));
    }

    private static MarketBarInput Bar() => new("SPY", DateTimeOffset.Parse("2020-06-01T20:00:00Z"), 100, 100, 100, 100, 1,
        AdjustedClose: 50, AdjustedCloseBasis: "SplitAdjusted", AdjustmentVintage: new("factor-v1",
            DateTimeOffset.Parse("2020-06-01T20:00:00Z"), DateTimeOffset.Parse("2020-06-02T20:00:00Z"), new string('a', 64)));

    private static async Task BootstrapAsync(SqliteTestDatabase database)
    {
        var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options;
        await using var context = new TradingDbContext(options);
        await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
    }
}
