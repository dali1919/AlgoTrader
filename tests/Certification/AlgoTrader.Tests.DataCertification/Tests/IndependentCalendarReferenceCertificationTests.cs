using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class IndependentCalendarReferenceCertificationTests
{
    [TestCase("2026-03-06", 14, 21)]
    [TestCase("2026-03-09", 13, 20)]
    [TestCase("2026-10-30", 13, 20)]
    [TestCase("2026-11-02", 14, 21)]
    [TestCase("2026-11-27", 14, 18)]
    [TestCase("2026-12-24", 14, 18)]
    public async Task SaveAsync_OfficialAnnouncedSchedule_RetainsDstAndEarlyCloseUtcInstants(string date, int openHour, int closeHour)
    {
        var snapshot = ReadSnapshot();
        await using var database = SqliteTestDatabase.Create(nameof(IndependentCalendarReferenceCertificationTests));
        var store = new SqliteTradingCalendarStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);

        await store.SaveAsync(snapshot, CancellationToken.None);
        var restarted = new SqliteTradingCalendarStore(database.ConnectionString);
        var read = await restarted.GetCoveringAsync(snapshot.CalendarId, snapshot.From, snapshot.To, CancellationToken.None);

        var day = read!.Days.Single(day => day.Date == DateOnly.Parse(date));
        Assert.That(day.OpenUtc, Is.EqualTo(new DateTimeOffset(DateTime.Parse(date).AddHours(openHour).AddMinutes(30), TimeSpan.Zero)));
        Assert.That(day.CloseUtc, Is.EqualTo(new DateTimeOffset(DateTime.Parse(date).AddHours(closeHour), TimeSpan.Zero)));
        Assert.That(TimeZoneInfo.ConvertTime(day.OpenUtc!.Value, TimeZoneInfo.FindSystemTimeZoneById(snapshot.TimeZoneId)).TimeOfDay,
            Is.EqualTo(new TimeSpan(9, 30, 0)));
    }

    [Test]
    public void Validate_IndependentReference_HasCompleteYearAndRetainedPublisherFacts()
    {
        var snapshot = ReadSnapshot();
        var bytes = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Catalog", "nyse-2026-reference.json"));
        using var facts = JsonDocument.Parse(bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        TradingCalendarIntegrity.Validate(snapshot);

        Assert.That(snapshot.Days, Has.Length.EqualTo(365));
        Assert.That(snapshot.Days.Count(day => day.OpenUtc is not null), Is.EqualTo(251));
        Assert.That(snapshot.Id, Does.EndWith(hash));
        Assert.That(snapshot.Source, Does.Contain(hash));
        Assert.That(facts.RootElement.GetProperty("Sources").GetArrayLength(), Is.EqualTo(3));
        Assert.That(facts.RootElement.GetProperty("Kind").GetString(), Is.EqualTo("AnnouncedScheduleReference"));
        foreach (var day in snapshot.Days.Where(day => day.OpenUtc is not null))
        {
            var local = TimeZoneInfo.ConvertTime(day.OpenUtc!.Value, TimeZoneInfo.FindSystemTimeZoneById(snapshot.TimeZoneId));
            Assert.That(DateOnly.FromDateTime(local.DateTime), Is.EqualTo(day.Date));
            Assert.That(local.TimeOfDay, Is.EqualTo(new TimeSpan(9, 30, 0)));
        }
        Assert.That(snapshot.Days.Single(day => day.Date == new DateOnly(2026, 11, 26)).OpenUtc, Is.Null);
    }

    [TestCase("2025-03-07", 14, 21)]
    [TestCase("2025-03-10", 13, 20)]
    [TestCase("2025-10-31", 13, 20)]
    [TestCase("2025-11-03", 14, 21)]
    [TestCase("2025-07-03", 13, 17)]
    [TestCase("2025-11-28", 14, 18)]
    [TestCase("2025-12-24", 14, 18)]
    public async Task SaveAsync_HistoricalScheduleWithExceptionalClosure_RetainsUtcSession(string date, int openHour, int closeHour)
    {
        var snapshot = JsonSerializer.Deserialize<TradingCalendarSnapshot>(File.ReadAllText(
            Path.Combine(TestContext.CurrentContext.TestDirectory, "Catalog", "nyse-2025-snapshot.json")))!;
        await using var database = SqliteTestDatabase.Create(nameof(IndependentCalendarReferenceCertificationTests));
        var store = new SqliteTradingCalendarStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);

        await store.SaveAsync(snapshot, CancellationToken.None);
        var read = await new SqliteTradingCalendarStore(database.ConnectionString).GetCoveringAsync(
            snapshot.CalendarId, snapshot.From, snapshot.To, CancellationToken.None);

        var day = read!.Days.Single(item => item.Date == DateOnly.Parse(date));
        Assert.That(day.OpenUtc, Is.EqualTo(new DateTimeOffset(DateTime.Parse(date).AddHours(openHour).AddMinutes(30), TimeSpan.Zero)));
        Assert.That(day.CloseUtc, Is.EqualTo(new DateTimeOffset(DateTime.Parse(date).AddHours(closeHour), TimeSpan.Zero)));
        Assert.That(read.Days.Count(item => item.OpenUtc is not null), Is.EqualTo(250));
        Assert.That(read.Days.Single(item => item.Date == new DateOnly(2025, 1, 9)).ClosureReason, Is.EqualTo("National day of mourning"));
        var facts = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Catalog", "nyse-2025-reference.json"));
        Assert.That(read.Id, Does.EndWith(Convert.ToHexString(SHA256.HashData(facts)).ToLowerInvariant()));
    }

    private static TradingCalendarSnapshot ReadSnapshot() => JsonSerializer.Deserialize<TradingCalendarSnapshot>(
        File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Catalog", "nyse-2026-snapshot.json")))
        ?? throw new InvalidDataException("Missing announced calendar fixture.");
}
