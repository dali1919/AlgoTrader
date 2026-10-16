using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Infrastructure;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class AdjustedClosePersistenceTests
{
    private SqliteTestDatabase _database = null!;
    private AdoMarketBarRepository _repository = null!;
    private static readonly DateTimeOffset At = new(2025, 1, 1, 23, 0, 0, TimeSpan.Zero);
    private const string LegacyJson = "{\"Symbol\":\"A\",\"TimestampUtc\":\"2025-01-01T23:00:00+00:00\",\"Open\":100,\"High\":102,\"Low\":99,\"Close\":101,\"Volume\":1000,\"Provider\":\"Provider\",\"SourceInstrumentId\":null,\"SourceProviderSymbol\":null,\"CatalogVersionId\":null,\"Adjustment\":\"Unspecified\",\"BarSize\":\"1d\"}";

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(AdjustedClosePersistenceTests));
        await using var db = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(_database.ConnectionString).Options);
        await DatabaseBootstrap.InitializeAsync(db, CancellationToken.None);
        _repository = Repository();
    }

    [TearDown]
    public async Task TearDownAsync() => await _database.DisposeAsync();

    [Test]
    public async Task UpsertAsync_AdjustedQuote_RoundTripsWithoutChangingOhlcvAndSurvivesRestart()
    {
        var bar = Quote(50);

        var written = await _repository.UpsertWithResultAsync([bar], CancellationToken.None);
        var rows = await Repository().ReadAsync("A", At, At, 10, CancellationToken.None);
        var native = await _repository.ReadNativeObservationsAsync("A", At, DateTimeOffset.UtcNow,
            "StrictObservedAsOf", CancellationToken.None);

        Assert.That(written.Inserted, Is.EqualTo(1));
        Assert.That(rows.Single().Close, Is.EqualTo(101));
        Assert.That(rows.Single().High, Is.EqualTo(102));
        Assert.That(rows.Single().Volume, Is.EqualTo(1000));
        Assert.That(Adjusted(rows.Single()), Is.EqualTo(50));
        Assert.That(Basis(rows.Single()), Is.EqualTo("SplitAndDividendAdjusted"));
        Assert.That(Adjusted(native.Single()), Is.EqualTo(50));
        Assert.That(Basis(native.Single()), Is.EqualTo("SplitAndDividendAdjusted"));
    }

    [Test]
    public async Task UpsertAsync_AdjustedOnlyRevision_ReplayReversionAndKnowledgeCutoffPreserveVersions()
    {
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);
        var first = (await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None)).Single();
        await Task.Delay(2);

        var changed = await _repository.UpsertWithResultAsync([Quote(49)], CancellationToken.None);
        var replay = await _repository.UpsertWithResultAsync([Quote(49)], CancellationToken.None);
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);
        var revisions = await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);
        var old = await _repository.ReadRevisionsAsync("A", first.CapturedAt, CancellationToken.None);
        var beforeCapture = await _repository.ReadNativeObservationsAsync("A", At, At.AddDays(1),
            "StrictObservedAsOf", CancellationToken.None);

        Assert.That(changed.Updated, Is.EqualTo(1));
        Assert.That(replay.Unchanged, Is.EqualTo(1));
        Assert.That(replay.Affected, Is.Zero);
        Assert.That(revisions.Select(row => Adjusted(row.Bar)), Is.EqualTo(new double?[] { 50, 49, 50 }));
        Assert.That(old, Has.Length.EqualTo(1));
        Assert.That(Adjusted(old.Single().Bar), Is.EqualTo(50));
        Assert.That(beforeCapture, Is.Empty);
    }

    [Test]
    public async Task InsertMissingAsync_BackupAdjustedQuote_DoesNotReplaceCanonicalProvider()
    {
        await _repository.InsertMissingAsync([Quote(50)], CancellationToken.None);

        await _repository.InsertMissingAsync([Quote(25) with { Provider = "Backup" }], CancellationToken.None);
        var canonical = (await _repository.ReadAsync("A", At, At, 10, CancellationToken.None)).Single();
        var revisions = await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.That(canonical.Provider, Is.EqualTo("Provider"));
        Assert.That(Adjusted(canonical), Is.EqualTo(50));
        Assert.That(revisions.Select(row => Adjusted(row.Bar)), Is.EqualTo(new double?[] { 50, 25 }));
    }

    [Test]
    public async Task UpsertAsync_RawReplacement_ClearsPreviousAdjustedQuoteWithoutInventingValue()
    {
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);

        await _repository.UpsertAsync([Bar() with { Close = 102 }], CancellationToken.None);
        var canonical = (await _repository.ReadAsync("A", At, At, 10, CancellationToken.None)).Single();
        var revisions = await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);

        Assert.That(canonical.Close, Is.EqualTo(102));
        Assert.That(Adjusted(canonical), Is.Null);
        Assert.That(Basis(canonical), Is.Null);
        Assert.That(revisions, Has.Length.EqualTo(2));
    }

    [TestCase(0, "SplitAdjusted")]
    [TestCase(-1, "SplitAdjusted")]
    [TestCase(double.NaN, "SplitAdjusted")]
    [TestCase(double.PositiveInfinity, "SplitAdjusted")]
    [TestCase(50, null)]
    [TestCase(null, "SplitAdjusted")]
    [TestCase(50, "Raw")]
    [TestCase(50, "Unknown")]
    public async Task UpsertAsync_InvalidAdjustedQuote_RejectsWholeBatch(double? price, string? basis)
    {
        var bar = Bar() with { AdjustedClose = price, AdjustedCloseBasis = basis };

        Assert.ThrowsAsync<ArgumentException>(() => _repository.UpsertAsync([Bar() with { Symbol = "B" }, bar], CancellationToken.None));

        Assert.That(await _repository.ReadAsync("B", At, At, 10, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task ReadRevisionsAsync_LegacyPayloadAndHash_StayByteCompatible()
    {
        Assert.That(JsonSerializer.Serialize(Bar()), Is.EqualTo(LegacyJson));
        await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO market_bar_revisions(id,symbol,bar_ticks,provider,bar_size,adjustment,data_hash,payload_json,captured_ticks) VALUES('legacy','A',$at,'Provider','1d','Unspecified',$hash,$json,$captured)";
            command.Parameters.AddWithValue("$at", At.UtcTicks);
            command.Parameters.AddWithValue("$captured", DateTimeOffset.UtcNow.UtcTicks);
            command.Parameters.AddWithValue("$json", LegacyJson);
            command.Parameters.AddWithValue("$hash", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(LegacyJson.Replace("\"Provider\":\"Provider\"", "\"Provider\":\"PROVIDER\"")))));
            await command.ExecuteNonQueryAsync();
        }

        var revision = (await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None)).Single();

        Assert.That(revision.Id, Is.EqualTo("legacy"));
        Assert.That(Adjusted(revision.Bar), Is.Null);
    }

    [Test]
    public async Task UpsertAsync_AdjustedWriteFailure_RollsBackCanonicalAndRevisionTogether()
    {
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER reject_adjusted_update BEFORE UPDATE ON MarketBars BEGIN SELECT RAISE(ABORT, 'Injected adjusted failure'); END;";
            await command.ExecuteNonQueryAsync();
        }

        Assert.ThrowsAsync<SqliteException>(() => _repository.UpsertAsync([Quote(48) with { Symbol = "B" }, Quote(49)], CancellationToken.None));

        Assert.That(await _repository.ReadAsync("B", At, At, 10, CancellationToken.None), Is.Empty);
        Assert.That(Adjusted((await _repository.ReadAsync("A", At, At, 10, CancellationToken.None)).Single()), Is.EqualTo(50));
        Assert.That(await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None), Has.Length.EqualTo(1));
        Assert.That(await _repository.ReadRevisionsAsync("B", DateTimeOffset.UtcNow, CancellationToken.None), Is.Empty);
    }

    private AdoMarketBarRepository Repository() => new(_database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);

    [TestCase(false)]
    [TestCase(true)]
    public async Task InitializeAsync_LegacyAdjustedHistory_TransfersCanonicalAndImmutableQuoteWithoutLoss(bool existingTarget)
    {
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);
        var original = (await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None)).Single();
        var options = SpecialistDatabaseOptions.Create(Path.Combine(Path.GetDirectoryName(_database.DatabasePath)!, "adjusted-transfer-" + Guid.NewGuid().ToString("N")));
        if (existingTarget)
        {
            await new SqliteSpecialistPersistenceProvider(options).InitializeAsync(CancellationToken.None);
        }
        var provider = new SqliteSpecialistPersistenceProvider(options, _database.ConnectionString);

        await provider.InitializeAsync(CancellationToken.None);
        var target = provider.Resolve<IMarketBarRepository>(PersistenceDomain.Risk);
        var canonical = (await target.ReadAsync("A", At, At, 10, CancellationToken.None)).Single();
        var revision = (await target.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None)).Single();

        Assert.That(Adjusted(canonical), Is.EqualTo(50));
        Assert.That(Adjusted(revision.Bar), Is.EqualTo(50));
        Assert.That(revision.Id, Is.EqualTo(original.Id));
        Assert.That(revision.CapturedAt, Is.EqualTo(original.CapturedAt));
        await provider.InitializeAsync(CancellationToken.None);
        Assert.That(await target.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task ReadAsync_LegacyDatabase_MigratesOnceWithoutChangingExistingPrices()
    {
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO MarketBars(Symbol,TimestampUtc,Open,High,Low,Close,Volume,Provider) VALUES('A',$at,100,102,99,101,1000,'Provider')";
            command.Parameters.AddWithValue("$at", At.ToString("O"));
            await command.ExecuteNonQueryAsync();
        }

        var row = (await _repository.ReadAsync("A", At, At, 10, CancellationToken.None)).Single();
        await Repository().ReadAsync("A", At, At, 10, CancellationToken.None);

        Assert.That(row.Close, Is.EqualTo(101));
        Assert.That(Adjusted(row), Is.Null);
        await using var connection = await _database.OpenConnectionAsync();
        await using var audit = connection.CreateCommand();
        audit.CommandText = "SELECT COUNT(*) FROM pragma_table_info('MarketBars') WHERE name IN ('AdjustedClose','AdjustedCloseBasis')";
        Assert.That(Convert.ToInt32(await audit.ExecuteScalarAsync()), Is.EqualTo(2));
        audit.CommandText = "SELECT COUNT(*) FROM data_model_migrations WHERE component='market-adjusted-close' AND version=1";
        Assert.That(Convert.ToInt32(await audit.ExecuteScalarAsync()), Is.EqualTo(1));
    }

    [Test]
    public async Task ReadRevisionsAsync_AdjustedPayloadTampering_RejectsChecksumMismatch()
    {
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "DROP TRIGGER immutable_market_revision; UPDATE market_bar_revisions SET payload_json=json_set(payload_json,'$.AdjustedClose',49)";
            await command.ExecuteNonQueryAsync();
        }

        Assert.ThrowsAsync<InvalidDataException>(() => _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None));
    }

    [Test]
    public async Task UpsertAsync_ConcurrentAdjustedQuotes_CountsOneInsertionAndOneRevision()
    {
        await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            Repository().UpsertWithResultAsync([Quote(50)], CancellationToken.None))));

        Assert.That(results.Sum(row => row.Inserted), Is.EqualTo(1));
        Assert.That(results.Sum(row => row.Unchanged), Is.EqualTo(3));
        var revisions = await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.That(revisions, Has.Length.EqualTo(1));
        Assert.That(Adjusted(revisions.Single().Bar), Is.EqualTo(50));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CopyAsync_OldOrIncompleteSourceSchema_PreservesNullsOrRejectsWithoutPartialCopy(bool incomplete)
    {
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO MarketBars(Symbol,TimestampUtc,Open,High,Low,Close,Volume,Provider) VALUES('A',$at,100,102,99,101,1000,'Provider')";
            command.Parameters.AddWithValue("$at", At.ToString("O"));
            await command.ExecuteNonQueryAsync();
            if (incomplete)
            {
                command.CommandText = "ALTER TABLE MarketBars ADD COLUMN AdjustedClose REAL NULL";
                await command.ExecuteNonQueryAsync();
            }
        }
        var options = SpecialistDatabaseOptions.Create(Path.Combine(Path.GetDirectoryName(_database.DatabasePath)!, "old-transfer-" + Guid.NewGuid().ToString("N")));
        var provider = new SqliteSpecialistPersistenceProvider(options);
        await provider.InitializeAsync(CancellationToken.None);
        var target = provider.Resolve<IMarketBarRepository>(PersistenceDomain.Risk);

        if (incomplete)
        {
            Assert.ThrowsAsync<InvalidDataException>(() => LegacyMarketHistoryTransfer.CopyAsync(_database.ConnectionString,
                options.Connection(PersistenceDomain.Risk), CancellationToken.None));
            Assert.That(await target.ReadAsync("A", At, At, 10, CancellationToken.None), Is.Empty);
        }
        else
        {
            await LegacyMarketHistoryTransfer.CopyAsync(_database.ConnectionString, options.Connection(PersistenceDomain.Risk), CancellationToken.None);
            var copied = (await target.ReadAsync("A", At, At, 10, CancellationToken.None)).Single();
            Assert.That(copied.Close, Is.EqualTo(101));
            Assert.That(copied.AdjustedClose, Is.Null);
            Assert.That(copied.AdjustedCloseBasis, Is.Null);
        }
        await using var source = await _database.OpenConnectionAsync();
        await using var check = source.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('MarketBars') WHERE name='AdjustedCloseBasis'";
        Assert.That(Convert.ToInt32(await check.ExecuteScalarAsync()), Is.Zero, "Legacy source schema must remain untouched.");
    }

    [TestCase(0, "SplitAdjusted")]
    [TestCase(50, null)]
    [TestCase(null, "SplitAdjusted")]
    [TestCase(double.PositiveInfinity, "SplitAdjusted")]
    public async Task UpdateAsync_InvalidAdjustedSql_RejectsInvalidDirectWrites(double? price, string? basis)
    {
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE MarketBars SET AdjustedClose=$price,AdjustedCloseBasis=$basis";
        command.Parameters.AddWithValue("$price", (object?)price ?? DBNull.Value);
        command.Parameters.AddWithValue("$basis", (object?)basis ?? DBNull.Value);

        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());

        var saved = (await _repository.ReadAsync("A", At, At, 10, CancellationToken.None)).Single();
        Assert.That(saved.AdjustedClose, Is.EqualTo(50));
        Assert.That(saved.AdjustedCloseBasis, Is.EqualTo("SplitAndDividendAdjusted"));
    }

    [Test]
    public async Task UpsertAsync_ConventionOnlyChange_IsARevisionWithoutChangingEitherPrice()
    {
        await _repository.UpsertAsync([Quote(50)], CancellationToken.None);

        var result = await _repository.UpsertWithResultAsync([Quote(50) with { AdjustedCloseBasis = "SplitAdjusted" }], CancellationToken.None);
        var row = (await _repository.ReadAsync("A", At, At, 10, CancellationToken.None)).Single();

        Assert.That(result.Updated, Is.EqualTo(1));
        Assert.That(row.Close, Is.EqualTo(101));
        Assert.That(row.AdjustedClose, Is.EqualTo(50));
        Assert.That(row.AdjustedCloseBasis, Is.EqualTo("SplitAdjusted"));
        Assert.That(await _repository.ReadRevisionsAsync("A", DateTimeOffset.UtcNow, CancellationToken.None), Has.Length.EqualTo(2));
    }

    private static MarketBarInput Bar() => new("A", At, 100, 102, 99, 101, 1000, "Provider");

    private static MarketBarInput Quote(double adjusted)
    {
        var values = JsonSerializer.SerializeToElement(Bar()).EnumerateObject()
            .ToDictionary(property => property.Name, property => (object?)property.Value);
        values["AdjustedClose"] = adjusted;
        values["AdjustedCloseBasis"] = "SplitAndDividendAdjusted";
        return JsonSerializer.Deserialize<MarketBarInput>(JsonSerializer.Serialize(values))
            ?? throw new InvalidDataException("Adjusted quote fixture is absent.");
    }

    private static double? Adjusted(object value) => value switch
    {
        MarketBarInput bar => bar.AdjustedClose,
        NativeMarketObservation observation => observation.AdjustedClose,
        _ => throw new ArgumentException("Unsupported quote fixture.")
    };

    private static string? Basis(object value) => value switch
    {
        MarketBarInput bar => bar.AdjustedCloseBasis,
        NativeMarketObservation observation => observation.AdjustedCloseBasis,
        _ => throw new ArgumentException("Unsupported quote fixture.")
    };
}
