using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using AlgoTrader.Tests.DataCertification.Fixtures;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class MacroTemporalCertificationTests
{
    private static readonly DateOnly ObservationDate = new(2008, 1, 1);
    private static readonly DateTimeOffset Release = new(2008, 2, 1, 13, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Capture = Release.AddDays(1);
    private SqliteTestDatabase? _database;
    private SqliteTestDatabase Database => _database ?? throw new InvalidOperationException("Fixture is not initialized.");

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(MacroTemporalCertificationTests));
        await Store(Capture).InitializeAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [TestCase("StrictObservedAsOf", 0, -1, 0)]
    [TestCase("HistoricalReconstruction", 0, -1, 0)]
    [TestCase("StrictObservedAsOf", 0, 0, 0)]
    [TestCase("HistoricalReconstruction", 0, 0, 1)]
    [TestCase("StrictObservedAsOf", 1, -1, 0)]
    [TestCase("StrictObservedAsOf", 1, 0, 1)]
    [TestCase("StrictObservedAsOf", 1, 1, 1)]
    [Property("CertificationCase", "LC-MACRO-001")]
    public async Task ReadVintagesAsync_PublicationAndObservationBoundaries_ApplyDeclaredTemporalMode(
        string mode, int daysAfterRelease, int ticks, int expectedCount)
    {
        // Arrange
        await SaveAsync(Store(Capture), 100, Release);
        var cutoff = Release.AddDays(daysAfterRelease).AddTicks(ticks);

        // Act
        var rows = await Store(Capture).ReadVintagesAsync("GDP", cutoff, mode, CancellationToken.None);

        // Assert
        Assert.That(rows, Has.Length.EqualTo(expectedCount));
        if (rows.Length > 0)
        {
            Assert.That(rows.Single().AvailableAtUtc, Is.EqualTo(Release));
            Assert.That(rows.Single().RecordedAtUtc, Is.EqualTo(Capture));
        }
    }

    [Test]
    [Property("CertificationCase", "LC-MACRO-002")]
    public async Task SaveAsync_ReplayAtLaterCapture_PreservesFirstObservedIdentity()
    {
        // Arrange
        await SaveAsync(Store(Capture), 100, Release);
        var first = (await Store(Capture).ReadVintagesAsync("GDP", Capture, "StrictObservedAsOf", CancellationToken.None)).Single();

        // Act
        await SaveAsync(Store(Capture.AddMonths(1)), 100, Release);
        var replayed = await Store(Capture).ReadVintagesAsync("GDP", Capture.AddMonths(2), "StrictObservedAsOf", CancellationToken.None);

        // Assert
        Assert.That(replayed, Has.Length.EqualTo(1));
        Assert.That(replayed.Single(), Is.EqualTo(first));
    }

    [Test]
    [Property("CertificationCase", "LC-MACRO-003")]
    public async Task ReadVintagesAsync_LaterRevision_DoesNotRewriteEarlierKnowledge()
    {
        // Arrange
        await SaveAsync(Store(Capture), 100, Release);
        var revisedRelease = Release.AddMonths(1);
        var revisedCapture = revisedRelease.AddDays(1);
        await SaveAsync(Store(revisedCapture), 102, revisedRelease);

        // Act
        var old = await Store(Capture).ReadVintagesAsync("GDP", Capture, "StrictObservedAsOf", CancellationToken.None);
        var current = await Store(Capture).ReadVintagesAsync("GDP", revisedCapture, "StrictObservedAsOf", CancellationToken.None);

        // Assert
        Assert.That(old.Select(row => row.Value), Is.EqualTo(new[] { 100d }));
        Assert.That(current.Select(row => row.Value), Is.EqualTo(new[] { 100d, 102d }));
        Assert.That(current.Select(row => row.VersionId).Distinct().Count(), Is.EqualTo(2));
    }

    [Test]
    [Property("CertificationCase", "LC-MACRO-004")]
    public async Task ReadVintagesAsync_SameReleaseCorrectedAfterCapture_RetainsBothObservedValues()
    {
        // Arrange
        await SaveAsync(Store(Capture), 100, Release);
        await SaveAsync(Store(Capture.AddDays(1)), 99, Release);

        // Act
        var old = await Store(Capture).ReadVintagesAsync("GDP", Capture, "StrictObservedAsOf", CancellationToken.None);
        var current = await Store(Capture).ReadVintagesAsync("GDP", Capture.AddDays(1), "StrictObservedAsOf", CancellationToken.None);

        // Assert
        Assert.That(old.Single().Value, Is.EqualTo(100));
        Assert.That(current.Select(row => row.Value), Is.EquivalentTo(new[] { 100d, 99d }));
        Assert.That(current.Select(row => row.RecordedAtUtc), Is.EquivalentTo(new[] { Capture, Capture.AddDays(1) }));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    [Property("CertificationCase", "LC-MACRO-005")]
    public async Task SaveAsync_NonFiniteObservation_RejectsWithoutRetainingVersion(double value)
    {
        // Arrange
        var store = Store(Capture);

        // Act / Assert
        Assert.ThrowsAsync<ArgumentException>(() => SaveAsync(store, value, Release));
        Assert.That(await store.ReadVintagesAsync("GDP", Capture, "StrictObservedAsOf", CancellationToken.None), Is.Empty);
    }

    [Test]
    [Property("CertificationCase", "LC-MACRO-006")]
    public async Task ReadVintagesAsync_OtherSeries_IsExcludedFromRequestedSeries()
    {
        // Arrange
        await SaveAsync(Store(Capture), 100, Release);
        await Store(Capture).SaveAsync("UNRATE", ObservationDate, 5, Release, "ALFRED-vintage", CancellationToken.None);

        // Act
        var rows = await Store(Capture).ReadVintagesAsync("GDP", Capture, "StrictObservedAsOf", CancellationToken.None);

        // Assert
        Assert.That(rows, Has.Length.EqualTo(1));
        Assert.That(rows.Single().Series, Is.EqualTo("GDP"));
    }

    [Test]
    [Property("CertificationCase", "LC-MACRO-007")]
    public async Task ReadVintagesAsync_PayloadTampering_RejectsChecksumMismatch()
    {
        // Arrange
        await SaveAsync(Store(Capture), 100, Release);
        await using var connection = await Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DROP TRIGGER immutable_macro_source_update; UPDATE macro_source_versions SET payload_json=json_set(payload_json,'$.Value',999);";
        await command.ExecuteNonQueryAsync();

        // Act / Assert
        Assert.ThrowsAsync<InvalidDataException>(() => Store(Capture).ReadVintagesAsync("GDP", Capture,
            "StrictObservedAsOf", CancellationToken.None));
    }

    [Test]
    [Property("CertificationCase", "LC-MACRO-008")]
    public async Task SaveAsync_ReleaseBeforeObservation_RejectsImpossibleChronology()
    {
        // Arrange
        var store = Store(Capture);
        var prematureRelease = new DateTimeOffset(2007, 12, 31, 0, 0, 0, TimeSpan.Zero);

        // Act / Assert
        Assert.ThrowsAsync<ArgumentException>(() => SaveAsync(store, 100, prematureRelease));
        Assert.That(await store.ReadVintagesAsync("GDP", Capture, "StrictObservedAsOf", CancellationToken.None), Is.Empty);
    }

    [Test]
    [Property("CertificationCase", "LC-MACRO-009")]
    public async Task SaveAsync_EquivalentOffsetRelease_DoesNotCreateAnotherVintage()
    {
        // Arrange
        await SaveAsync(Store(Capture), 100, Release);

        // Act
        await SaveAsync(Store(Capture.AddDays(1)), 100, Release.ToOffset(TimeSpan.FromHours(2)));
        var rows = await Store(Capture).ReadVintagesAsync("GDP", Capture.AddDays(1), "StrictObservedAsOf", CancellationToken.None);

        // Assert
        Assert.That(rows, Has.Length.EqualTo(1));
        Assert.That(rows.Single().AvailableAtUtc.Offset, Is.EqualTo(TimeSpan.Zero));
        Assert.That(rows.Single().RecordedAtUtc, Is.EqualTo(Capture));
    }

    private SqliteMacroSourceStore Store(DateTimeOffset capturedAt) =>
        new(Database.ConnectionString, new FixedCertificationClock(capturedAt));

    private static Task SaveAsync(SqliteMacroSourceStore store, double value, DateTimeOffset release) =>
        store.SaveAsync("GDP", ObservationDate, value, release, "ALFRED-vintage", CancellationToken.None);
}
