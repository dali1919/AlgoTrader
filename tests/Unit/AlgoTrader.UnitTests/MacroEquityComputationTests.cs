using AlgoTrader.Domain;
using AlgoTrader.Macro;
using AlgoTrader.Equity;
namespace AlgoTrader.UnitTests;
[TestFixture]
public sealed class MacroEquityComputationTests
{
    private static readonly DateTimeOffset Cutoff = new(2024, 3, 1, 0, 0, 0, TimeSpan.Zero);
    private static AnalysisContext Context(string[] scope) => new("c-test", Cutoff, 1, "months",
        "HistoricalReconstruction", "native-source-v1", scope, [], "test", new string('A', 64));
    private static NativeMacroVintage Vintage(string id, string series, DateOnly date, double value,
        DateTimeOffset? available = null) => new(id, series, date, value, available ?? Cutoff.AddDays(-1),
            "ALFRED-vintage", Cutoff.AddDays(1));
    [Test]
    public void Compute_MonthlyVintages_CalculatesChangesAndContiguousInflation()
    {
        var inputs = Enumerable.Range(0, 13).Select(i => Vintage("cpi-" + i, "CPIAUCSL",
            new DateOnly(2023, 1, 1).AddMonths(i), 100 + i)).Concat(new[]
            {
                Vintage("rate-1", "FEDFUNDS", new(2023, 12, 1), 5),
                Vintage("rate-2", "FEDFUNDS", new(2024, 1, 1), 5.5),
                Vintage("unrate-1", "UNRATE", new(2023, 12, 1), 4),
                Vintage("unrate-2", "UNRATE", new(2024, 1, 1), 4.1)
            }).ToArray();

        var result = DeterministicMacroAgent.Compute(Context(["FEDFUNDS", "CPIAUCSL", "UNRATE"]), inputs);

        Assert.That(result.Regime, Is.EqualTo("tightening"));
        Assert.That(result.Metrics.Single(x => x.Name == "CPIAUCSL.yoy").Value, Is.EqualTo(12).Within(0.00001));
        Assert.That(result.Evidence!.Single(x => x.Metric == "CPIAUCSL.yoy").SourceVersionIds, Has.Length.EqualTo(13));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(result), Is.EqualTo(System.Text.Json.JsonSerializer.Serialize(DeterministicMacroAgent.Compute(Context(["FEDFUNDS", "CPIAUCSL", "UNRATE"]), inputs.Reverse().ToArray()))));
    }
    [Test]
    public void Compute_FutureRevisionAndMissingMonths_DoesNotLeakOrFabricate()
    {
        NativeMacroVintage[] inputs = [Vintage("old", "FEDFUNDS", new(2024, 1, 1), 5),
            Vintage("future", "FEDFUNDS", new(2024, 1, 1), 99, Cutoff.AddDays(1)),
            Vintage("older", "FEDFUNDS", new(2023, 12, 1), 4.5),
            Vintage("cpi", "CPIAUCSL", new(2024, 1, 1), 120)];

        var result = DeterministicMacroAgent.Compute(Context(["FEDFUNDS", "CPIAUCSL"]), inputs);

        Assert.That(result.Metrics.Single(x => x.Name == "FEDFUNDS.level").Value, Is.EqualTo(5));
        Assert.That(result.Metrics.Single(x => x.Name == "CPIAUCSL.yoy").Value, Is.Null);
        Assert.That(result.Warnings, Does.Contain("CPIAUCSL: thirteen contiguous monthly observations required"));
    }
    [Test]
    public void Compute_UnsupportedFrequencyAndNonfiniteData_ReportsUnavailable()
    {
        var result = DeterministicMacroAgent.Compute(Context(["GDPC1", "FEDFUNDS"]),
            [Vintage("invalid", "FEDFUNDS", new(2024, 1, 1), double.NaN)]);

        Assert.That(result.Regime, Is.EqualTo("unavailable"));
        Assert.That(result.Warnings, Does.Contain("GDPC1: unsupported series frequency/unit profile"));
        Assert.That(result.Metrics.All(x => x.Value is null), Is.True);
    }
    private static CorporateFact Fact(string name, decimal? value, string unit = "USD", bool duration = true) =>
        new("us-gaap", name, value, unit, duration ? new DateOnly(2023, 1, 1) : null,
            new(2023, 12, 31), new(2024, 2, 1), "0000000001-24-000001", 2023, "FY", "/facts/" + name + "/" + unit);
    private static CorporateReportSource Report(CorporateFact[] facts, string form = "10-K") =>
        new("filing-1", "sec:0000000001", "0000000001-24-000001", form, Cutoff.AddDays(-28),
            Cutoff.AddDays(-27), "document-1", "complete", "facts-1", facts);
    [Test]
    public void Compute_AnnualOfficialFacts_ProducesPeriodMatchedRatiosAndEvidence()
    {
        var report = Report([Fact("RevenueFromContractWithCustomerExcludingAssessedTax", 100),
            Fact("NetIncomeLoss", 20), Fact("WeightedAverageNumberOfDilutedSharesOutstanding", 10, "shares"),
            Fact("StockholdersEquity", 80, duration: false), Fact("CommonStockSharesOutstanding", 10, "shares", false)]);

        var result = DeterministicEquityAgent.Compute(Context([report.IssuerId]), [report]);

        Assert.That(result.Metrics.Single(x => x.Name == "net_margin").Value, Is.EqualTo(20));
        Assert.That(result.Metrics.Single(x => x.Name == "diluted_eps").Value, Is.EqualTo(2));
        Assert.That(result.InstrumentId, Is.Null, "SEC issuer identity is not a proven tradable instrument.");
        Assert.That(result.IssuerId, Is.EqualTo(report.IssuerId));
        Assert.That(result.Metrics.Single(x => x.Name == "book_value_per_share").Value, Is.EqualTo(8));
        Assert.That(result.Evidence!.Single(x => x.Metric == "net_margin").FactPaths, Has.Length.EqualTo(2));
        Assert.That(result.Metrics.Single(x => x.Name == "price_earnings").Value, Is.Null);
    }
    [TestCase(0)]
    [TestCase(-1)]
    public void Compute_NonpositiveDenominator_ReturnsUnavailableWithoutInfinity(decimal denominator)
    {
        var report = Report([Fact("Revenues", denominator), Fact("NetIncomeLoss", 20)]);

        var result = DeterministicEquityAgent.Compute(Context([report.IssuerId]), [report]);

        Assert.That(result.Metrics.Single(x => x.Name == "net_margin").Value, Is.Null);
    }
    [Test]
    public void Compute_QuarterlyOrCurrencyMismatch_DoesNotInventTtmOrConvertCurrencies()
    {
        var report = Report([Fact("Revenues", 100, "EUR"), Fact("NetIncomeLoss", 20)]);

        var mismatch = DeterministicEquityAgent.Compute(Context([report.IssuerId]), [report]);
        var quarter = DeterministicEquityAgent.Compute(Context([report.IssuerId]), [report with { Form = "10-Q" }]);

        Assert.That(mismatch.Metrics.Single(x => x.Name == "net_margin").Value, Is.Null);
        Assert.That(quarter.Warnings, Does.Contain("annual reported method does not support quarterly/TTM filings"));
    }
    [Test]
    public void Compute_FutureAmendment_SelectsAdmissibleOriginalOnly()
    {
        var original = Report([Fact("Revenues", 100), Fact("NetIncomeLoss", 20)]);
        var future = original with { Id = "future", Form = "10-K/A", PublishedAtUtc = Cutoff.AddDays(1), Facts = [Fact("Revenues", 1), Fact("NetIncomeLoss", 99)] };

        var result = DeterministicEquityAgent.Compute(Context([original.IssuerId]), [original, future]);

        Assert.That(result.Metrics.Single(x => x.Name == "net_margin").Value, Is.EqualTo(20));
        Assert.That(result.Evidence!.All(x => x.FilingVersionId == original.Id), Is.True);
    }
}
