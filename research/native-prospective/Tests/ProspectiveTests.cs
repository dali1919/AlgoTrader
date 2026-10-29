using AlgoTrader.Domain;
using AlgoTrader.Technical.ML;
using Microsoft.Data.Sqlite;
using NativeProspective;
using NUnit.Framework;

namespace NativeProspectiveTests;

public sealed class ProspectiveTests
{
    [Test]
    public void Ledger_ReopenAndAttemptMutation_PreservesImmutableHashChain()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        try
        {
            var ledger = new ProspectiveLedger(path);
            ledger.Append("registration", "one", "{\"a\":1}");
            var reopened = new ProspectiveLedger(path);
            Assert.That(reopened.ReadAll().Single().Payload, Is.EqualTo("{\"a\":1}"));
            Assert.Throws<InvalidOperationException>(() => reopened.Append("registration", "one", "changed"));
            using var connection = new SqliteConnection("Data Source=" + path);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Events SET Payload='changed'";
            Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
            command.CommandText = "DELETE FROM Events";
            Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
            Assert.That(reopened.ReadAll(), Has.Length.EqualTo(1));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void Target_MissingFutureSessionOrChangedPrefix_RefusesScoring(int corruption)
    {
        var days = Days();
        var initial = new TechnicalMlSeries("A", "SplitAdjustedOHLCNoDividends", [Bar(days[0], 100)]);
        var future = initial with { Bars = days.Select(day => Bar(day, 110)).ToArray() };
        future.Bars[0] = initial.Bars[0];
        if (corruption == 0)
        {
            future = future with { Bars = future.Bars.Where(bar => bar.Session != days[2].Date).ToArray() };
        }
        else if (corruption == 1)
        {
            future.Bars[0] = Bar(days[0], 50);
        }
        else
        {
            future = future with { PriceConvention = "Raw" };
        }
        Assert.Throws<InvalidDataException>(() => ProspectiveRules.Target(initial, future, days, days[^1].CloseUtc!.Value));
    }

    [Test]
    public void Target_WeekendAndFifthSession_UsesNextOpenAndCostsOnlyWhenMature()
    {
        var days = Days();
        var original = new TechnicalMlSeries("A", "SplitAdjustedOHLCNoDividends", [Bar(days[0], 100)]);
        var future = original with { Bars = days.Select(day => Bar(day, 110)).ToArray() };
        future.Bars[0] = original.Bars[0];
        Assert.That(ProspectiveRules.Target(original, future, days, days[^1].CloseUtc!.Value.AddTicks(-1)), Is.Null);
        Assert.That(ProspectiveRules.Target(original, future, days, days[^1].CloseUtc!.Value), Is.EqualTo(.0978).Within(1e-12));
    }

    [TestCase(-1, false)]
    [TestCase(0, true)]
    [TestCase(1, true)]
    public void IssueWindow_EntryOpenBoundary_RejectsAtOrAfterOpen(int ticks, bool rejected)
    {
        var days = Days();
        var at = days[1].OpenUtc!.Value.AddTicks(ticks);
        if (rejected)
        {
            Assert.Throws<InvalidDataException>(() => ProspectiveRules.RequireIssueWindow(days[0], days[1], at));
        }
        else
        {
            Assert.DoesNotThrow(() => ProspectiveRules.RequireIssueWindow(days[0], days[1], at));
        }
    }

    private static CalendarDay[] Days() => new[] { 0, 3, 4, 5, 6, 7 }.Select(offset =>
    {
        var date = new DateOnly(2026, 10, 30).AddDays(offset);
        return new CalendarDay(date, new DateTimeOffset(date.ToDateTime(new TimeOnly(13, 30)), TimeSpan.Zero),
            new DateTimeOffset(date.ToDateTime(new TimeOnly(20, 0)), TimeSpan.Zero));
    }).ToArray();

    private static TechnicalMlBar Bar(CalendarDay day, double close) => new(day.Date, day.CloseUtc!.Value, 100, 120, 90, close, 1000);
}
