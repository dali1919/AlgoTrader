using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using AlgoTrader.Host.Controllers;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.IntegrationTests;

public sealed class IndependentCalendarWorkflowTests
{
    private static readonly DateOnly Start = new(2025, 1, 6);

    [Test]
    public void Evaluate_IdenticalPeerHolesCannotClaimAnIndependentCalendar()
    {
        var assets = new[] { Asset("A"), Asset("B") };
        var observed = new HashSet<DateOnly> { Start, Start.AddDays(2) };
        var dates = new Dictionary<string, HashSet<DateOnly>> { ["A"] = observed, ["B"] = observed };
        var boundaries = assets.ToDictionary(asset => asset.Id, asset => new MarketBarCoverage(asset.Id, Start, Start.AddDays(2)));

        var result = MarketCoverageEvaluator.Evaluate(assets, dates, boundaries, Start, Start.AddDays(2));

        Assert.That(result.All(item => !item.HasReferenceCalendar), Is.True,
            "Two peer series with the same hole do not prove the expected exchange sessions.");
    }

    [Test]
    public async Task SaveAsync_RestartRetainsClosedDaysAndHalfDaySessionTimes()
    {
        await using var database = SqliteTestDatabase.Create(nameof(IndependentCalendarWorkflowTests));
        var store = new SqliteTradingCalendarStore(database.ConnectionString);
        var snapshot = Snapshot();
        await store.InitializeAsync(CancellationToken.None);

        await store.SaveAsync(snapshot, CancellationToken.None);
        await store.SaveAsync(snapshot, CancellationToken.None);
        var restarted = new SqliteTradingCalendarStore(database.ConnectionString);
        await restarted.InitializeAsync(CancellationToken.None);
        var persisted = await restarted.GetCoveringAsync("TEST", Start, Start.AddDays(2), CancellationToken.None);

        Assert.That(persisted, Is.Not.Null);
        Assert.That(persisted!.Id, Is.EqualTo(snapshot.Id));
        Assert.That(persisted.Days[1].ClosureReason, Is.EqualTo("Fixture holiday"));
        Assert.That(persisted.Days[2].CloseUtc!.Value.Hour, Is.EqualTo(13));
        Assert.That(await restarted.GetCoveringAsync("TEST", Start.AddDays(-1), Start, CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(snapshot with
        {
            Source = "Conflicting calendar source"
        }, CancellationToken.None));
    }

    [TestCase("missing-day")]
    [TestCase("duplicate-day")]
    [TestCase("reversed-session")]
    [TestCase("closure-with-session")]
    [TestCase("unknown-zone")]
    public void Validate_IncompleteOrInconsistentScheduleRejectsFalseCoverage(string defect)
    {
        var snapshot = Snapshot();
        snapshot = defect switch
        {
            "missing-day" => snapshot with { Days = [snapshot.Days[0], snapshot.Days[2]] },
            "duplicate-day" => snapshot with { Days = [snapshot.Days[0], snapshot.Days[0], snapshot.Days[2]] },
            "reversed-session" => snapshot with { Days = [snapshot.Days[0] with { CloseUtc = snapshot.Days[0].OpenUtc }, snapshot.Days[1], snapshot.Days[2]] },
            "closure-with-session" => snapshot with { Days = [snapshot.Days[0] with { ClosureReason = "Closed" }, snapshot.Days[1], snapshot.Days[2]] },
            _ => snapshot with { TimeZoneId = "Unknown/Zone" }
        };

        Assert.Throws<ArgumentException>(() => TradingCalendarIntegrity.Validate(snapshot));
    }

    [Test]
    public void Evaluate_IndependentScheduleFindsCommonHoleAndRejectsUnexpectedClosedDayBar()
    {
        var assets = new[] { Asset("A"), Asset("B") };
        var dates = assets.ToDictionary(asset => asset.Id, _ => new HashSet<DateOnly> { Start });
        var boundaries = assets.ToDictionary(asset => asset.Id, asset => new MarketBarCoverage(asset.Id, Start, Start));
        var reference = new Dictionary<string, HashSet<DateOnly>> { ["TEST"] = [Start, Start.AddDays(2)] };

        var missing = MarketCoverageEvaluator.Evaluate(assets, dates, boundaries, Start, Start.AddDays(2), reference);
        dates["A"].Add(Start.AddDays(1));
        var unexpected = MarketCoverageEvaluator.Evaluate(assets, dates, boundaries, Start, Start.AddDays(2), reference);

        Assert.That(missing.All(item => item.HasReferenceCalendar && !item.IsComplete), Is.True);
        Assert.That(missing[0].MissingSessions, Is.EqualTo(new[] { Start.AddDays(2) }));
        Assert.That(unexpected.Single(item => item.Symbol == "A").UnexpectedSessions, Is.EqualTo(new[] { Start.AddDays(1) }));
    }

    [Test]
    public async Task CalendarApi_SaveReadInvalidScheduleAndConflictingVersionUseRealDatabase()
    {
        await using var database = SqliteTestDatabase.Create(nameof(IndependentCalendarWorkflowTests));
        var store = new SqliteTradingCalendarStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var controller = new CalendarsController(store);

        Assert.That(await controller.SaveAsync(Snapshot(), CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.GetAsync("TEST", Start, Start.AddDays(2), CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.GetAsync("Missing", Start, Start, CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.GetAsync("TEST", Start.AddDays(1), Start, CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.SaveAsync(Snapshot() with { Days = [] }, CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.SaveAsync(Snapshot() with { Source = "Changed" }, CancellationToken.None), Is.TypeOf<UnprocessableEntityObjectResult>());
    }

    [Test]
    public void Evaluate_DeclaredClosedWindowIsCompleteWithoutFalseMissingDataWarnings()
    {
        var result = MarketCoverageEvaluator.Evaluate([Asset("A")], new Dictionary<string, HashSet<DateOnly>>(),
            new Dictionary<string, MarketBarCoverage>(), Start, Start.AddDays(2),
            new Dictionary<string, HashSet<DateOnly>> { ["TEST"] = [] });

        Assert.That(result.Single().HasReferenceCalendar, Is.True);
        Assert.That(result.Single().IsComplete, Is.True);
        Assert.That(result.Single().CoverageRatio, Is.EqualTo(1));
        Assert.That(result.Single().Warnings, Is.Empty);
    }

    private static MarketDataAsset Asset(string symbol) =>
        new(symbol, symbol, "USD", "US", "ETF", new Dictionary<string, string>(), "TEST");

    private static TradingCalendarSnapshot Snapshot() => new("calendar-1", "TEST", "UTC", "Independent fixture schedule",
        Start, Start.AddDays(2),
        [new(Start, At(Start, 9), At(Start, 17)), new(Start.AddDays(1), null, null, "Fixture holiday"),
            new(Start.AddDays(2), At(Start.AddDays(2), 9), At(Start.AddDays(2), 13))]);

    private static DateTimeOffset At(DateOnly day, int hour) => new(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.Zero);
}
