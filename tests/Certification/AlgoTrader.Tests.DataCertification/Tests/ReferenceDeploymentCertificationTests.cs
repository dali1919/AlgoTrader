using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("ReferenceDeployment")]
[NonParallelizable]
public sealed class ReferenceDeploymentCertificationTests
{
    [Test]
    public async Task Restore_ActualRetainedMarketCorpus_RestartsReferenceApplicationsAndPreservesNativeInputs()
    {
        var root = FindRepository();
        var evidence = Path.Combine(root, "docs", "certification", "evidence", "lot2", "scoped-reference-deployment");
        var compressed = await File.ReadAllBytesAsync(Path.Combine(evidence, "corpus", "retained-corpus.json.gz"));
        using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(evidence, "corpus", "manifest.json")));
        Assert.That(Hash(compressed), Is.EqualTo(manifest.RootElement.GetProperty("CompressedSha256").GetString()));
        using var input = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var decoded = new MemoryStream();
        await input.CopyToAsync(decoded);
        var bytes = decoded.ToArray();
        Assert.That(bytes.Length, Is.LessThan(100 * 1024 * 1024));
        Assert.That(Hash(bytes), Is.EqualTo(manifest.RootElement.GetProperty("UncompressedSha256").GetString()));
        using var corpus = JsonDocument.Parse(bytes);
        var data = corpus.RootElement;
        var output = Path.Combine(root, "TestResults", "ReferenceDeployment", Guid.NewGuid().ToString("N"));
        var original = Path.Combine(output, "original");
        Directory.CreateDirectory(original);
        var options = SpecialistDatabaseOptions.Create(original);
        await new SqliteSpecialistPersistenceProvider(options).InitializeAsync(CancellationToken.None);
        var connection = options.Connection(AlgoTrader.Persistence.PersistenceDomain.Risk);
        await using (var setup = new SqliteConnection(connection))
        {
            await setup.OpenAsync();
            await using var command = setup.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL;";
            Assert.That((string?)await command.ExecuteScalarAsync(), Is.EqualTo("wal"));
        }
        var catalogs = new SqliteInstrumentCatalogStore(connection);
        await catalogs.InitializeAsync(CancellationToken.None);
        foreach (var row in data.GetProperty("Catalogs").EnumerateArray())
        {
            await catalogs.SaveAsync(row.Deserialize<InstrumentCatalogSnapshot>()!, CancellationToken.None);
        }
        var repository = new AdoMarketBarRepository(connection, NullLogger<AdoMarketBarRepository>.Instance);
        var inputs = data.GetProperty("MarketRows").EnumerateArray().Select(row => row.GetProperty("Input").Deserialize<MarketBarInput>()!).ToArray();
        Assert.That(inputs, Has.Length.EqualTo(54260));
        var affected = await repository.UpsertAsync(inputs, CancellationToken.None);
        Assert.That(affected, Is.GreaterThan(0));
        await repository.UpsertAsync(inputs.Where(row => row.Provider == "TwelveData").ToArray(), CancellationToken.None);
        await using (var probe = new SqliteConnection(connection))
        {
            await probe.OpenAsync();
            await using var command = probe.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM market_bar_revisions";
            Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(54260));
        }
        var expectedHashes = data.GetProperty("MarketRows").EnumerateArray().ToDictionary(row =>
            (row.GetProperty("Input").GetProperty("Symbol").GetString()!, row.GetProperty("Input").GetProperty("Provider").GetString()!,
                row.GetProperty("Input").GetProperty("TimestampUtc").GetDateTimeOffset()),
            row => row.GetProperty("OriginalContentHash").GetString()!);
        var primaryInputs = inputs.Where(row => row.Provider == "TwelveData").ToArray();
        var packageBytes = Encoding.UTF8.GetBytes(data.GetProperty("PriceReferencePackageText").GetString()!);
        var package = JsonSerializer.Deserialize<MarketCloseReferencePackage>(packageBytes)!;
        var captures = data.GetProperty("YahooCaptures").EnumerateArray().ToDictionary(row => row.GetProperty("Sha256").GetString()!,
            row => Encoding.UTF8.GetBytes(row.GetProperty("RawText").GetString()!));
        foreach (var pair in captures)
        {
            Assert.That(Hash(pair.Value), Is.EqualTo(pair.Key));
        }
        var calendarStore = new SqliteTradingCalendarStore(connection);
        await calendarStore.InitializeAsync(CancellationToken.None);
        await calendarStore.SaveAsync(data.GetProperty("Calendar").Deserialize<TradingCalendarSnapshot>()!, CancellationToken.None);
        var returns = new List<object>();
        var before = new List<NativeMarketObservation>();
        foreach (var instrument in data.GetProperty("Configuration").GetProperty("Instruments").EnumerateArray())
        {
            var symbol = instrument.GetProperty("Symbol").GetString()!;
            var identity = instrument.GetProperty("InstrumentId").GetString()!;
            var rows = await ReadAsync(repository, symbol, package.From, package.To);
            Assert.That(rows, Has.Length.EqualTo(5426));
            foreach (var row in rows)
            {
                Assert.That(row.ContentHash, Is.EqualTo(expectedHashes[(symbol, row.Provider, row.AvailableAtUtc)]));
            }
            before.AddRange(rows);
            var canonical = await repository.ReadAsync(symbol, new(package.From.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                new(package.To.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero), 10000, CancellationToken.None);
            Assert.That(canonical, Has.Count.EqualTo(2713));
            Assert.That(canonical.All(row => row.Provider == "TwelveData"), Is.True);
            var asset = new MarketDataAsset(symbol, symbol, "USD", "US", instrument.GetProperty("Kind").GetString()!,
                new Dictionary<string, string> { ["TwelveData"] = symbol, ["Alpaca"] = symbol }, "US_EQUITY", package.From,
                new(identity, symbol, symbol, "USD", instrument.GetProperty("Exchange").GetString()!, "America/New_York",
                    instrument.GetProperty("Kind").GetString()!, "US_EQUITY"), CatalogValidTo: package.To.AddDays(1))
            {
                PriceReconciliation = new(0.01, 0.0001, MinimumProviderCount: 2, RequireKnownCloseConvention: true)
            };
            var catalog = await catalogs.GetAsync(rows[0].CatalogVersionId!, CancellationToken.None);
            var cutoff = new DateTimeOffset(package.To.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero);
            var selected = YahooReferenceQualifiedMarketSelector.Select(rows, asset, cutoff, DateTimeOffset.UtcNow,
                packageBytes, Hash(packageBytes), captures, "HistoricalReconstruction", catalog);
            Assert.That(selected.Observations, Has.Length.EqualTo(2713));
            Assert.Throws<InvalidDataException>(() => YahooReferenceQualifiedMarketSelector.Select(rows, asset, cutoff,
                package.CapturedAtUtc.AddSeconds(-1), packageBytes, Hash(packageBytes), captures, "HistoricalReconstruction", catalog));
            var prices = primaryInputs.Where(row => row.Symbol == symbol).OrderBy(row => row.TimestampUtc)
                .Select(row => new GrossReturnPrice(DateOnly.FromDateTime(row.TimestampUtc.UtcDateTime), Convert.ToDecimal(row.Close))).ToArray();
            var actions = data.GetProperty("Actions").EnumerateArray().Where(row => row.GetProperty("InstrumentId").GetString() == identity)
                .Select(row => new GrossReturnAction(DateOnly.Parse(row.GetProperty("ExSession").GetString()!, CultureInfo.InvariantCulture),
                    decimal.Parse(row.GetProperty("SplitRatio").GetString()!, CultureInfo.InvariantCulture),
                    decimal.Parse(row.GetProperty("CashPerOldShare").GetString()!, CultureInfo.InvariantCulture))).ToArray();
            var series = GrossReinvestmentSeries.Build(prices, actions);
            returns.Add(new
            {
                InstrumentId = identity,
                Symbol = symbol,
                Prices = prices.Select((price, index) => new
                {
                    Session = price.Session.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Close = price.RawClose.ToString(CultureInfo.InvariantCulture),
                    SplitOnlyIndex = series[index].SplitOnlyIndex.ToString(CultureInfo.InvariantCulture),
                    GrossReinvestmentIndex = series[index].GrossReinvestmentIndex.ToString(CultureInfo.InvariantCulture)
                }).ToArray()
            });
        }
        Assert.That(before, Has.Count.EqualTo(54260));
        await File.WriteAllBytesAsync(Path.Combine(output, "production-returns.json"), JsonSerializer.SerializeToUtf8Bytes(returns));
        var content = Path.Combine(original, "content");
        Directory.CreateDirectory(content);
        await File.WriteAllBytesAsync(Path.Combine(content, "retained-corpus.json.gz"), compressed);
        await File.WriteAllBytesAsync(Path.Combine(output, "native-before.json"), JsonSerializer.SerializeToUtf8Bytes(before));
        SqliteConnection.ClearAllPools();
        await RunPythonAsync(root, output);
        var stopwatch = Stopwatch.StartNew();
        var restoredOptions = new SpecialistDatabaseOptions();
        foreach (var domain in Enum.GetValues<AlgoTrader.Persistence.PersistenceDomain>())
        {
            restoredOptions.Paths.Add(domain, Path.Combine(output, "restored", "databases", domain + ".db"));
        }
        await new SqliteSpecialistPersistenceProvider(restoredOptions).InitializeAsync(CancellationToken.None);
        var reopened = new AdoMarketBarRepository(restoredOptions.Connection(AlgoTrader.Persistence.PersistenceDomain.Risk),
            NullLogger<AdoMarketBarRepository>.Instance);
        var after = new List<NativeMarketObservation>();
        foreach (var symbol in inputs.Select(row => row.Symbol).Distinct())
        {
            after.AddRange(await ReadAsync(reopened, symbol, package.From, package.To));
        }
        Assert.That(after, Is.EqualTo(before));
        stopwatch.Stop();
        using var recovery = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(output, "recovery.json")));
        var measured = recovery.RootElement.GetProperty("RestoreAndStartupSeconds").GetDouble() + stopwatch.Elapsed.TotalSeconds;
        Assert.That(measured, Is.LessThanOrEqualTo(300));
        var damaged = Path.Combine(output, "incident-source", "risk.db");
        var damagedBefore = Hash(await File.ReadAllBytesAsync(damaged));
        var corruptOptions = new SpecialistDatabaseOptions();
        foreach (var pair in restoredOptions.Paths)
        {
            corruptOptions.Paths.Add(pair.Key, pair.Value);
        }
        corruptOptions.Paths[AlgoTrader.Persistence.PersistenceDomain.Risk] = damaged;
        Assert.ThrowsAsync<InvalidDataException>(() => new SqliteSpecialistPersistenceProvider(corruptOptions).InitializeAsync(CancellationToken.None));
        Assert.That(Hash(await File.ReadAllBytesAsync(damaged)), Is.EqualTo(damagedBefore));
        var result = new
        {
            CertificateId = "Lot2-HistoricalReconstruction-FixedBasket-CurrentVintage-v1",
            OperatingSystem = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            IsWindows = OperatingSystem.IsWindows(),
            NativeRowsVerified = after.Count,
            PrimaryRowsQualified = returns.Count * 2713,
            OriginalSourceContentHashesPreserved = true,
            FutureKnowledgeRejected = true,
            ProductionCorruptCopyRejected = true,
            ConfiguredJournalMode = "WAL",
            NativeBeforeSha256 = Hash(JsonSerializer.SerializeToUtf8Bytes(before)),
            NativeAfterSha256 = Hash(JsonSerializer.SerializeToUtf8Bytes(after)),
            NativeVerificationSeconds = stopwatch.Elapsed.TotalSeconds,
            EndToEndRecoverySeconds = measured,
            GlobalLot2Certified = false,
            Scope = "Actual market corpus in isolated reference deployment; other specialist stores initialized empty, not their financial certification"
        };
        await File.WriteAllBytesAsync(Path.Combine(output, "native-reopen.json"), JsonSerializer.SerializeToUtf8Bytes(result));
        await File.WriteAllTextAsync(Path.Combine(root, "TestResults", "ReferenceDeployment", "latest.txt"), output);
        TestContext.AddTestAttachment(Path.Combine(output, "native-reopen.json"));
    }

    private static Task<NativeMarketObservation[]> ReadAsync(AdoMarketBarRepository repository, string symbol, DateOnly first, DateOnly last) =>
        repository.ReadNativeObservationsAsync(symbol, new(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new(last.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero), "HistoricalReconstruction", CancellationToken.None);

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static async Task RunPythonAsync(string root, string output)
    {
        var python = Environment.GetEnvironmentVariable("LOT2_PYTHON") ?? "python3";
        var start = new ProcessStartInfo(python) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root };
        start.ArgumentList.Add(Path.Combine(root, "scripts", "test-lot2-reference-deployment.py"));
        start.ArgumentList.Add("--directory");
        start.ArgumentList.Add(output);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start reference-deployment drill.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var log = await stdout + await stderr;
        await File.WriteAllTextAsync(Path.Combine(output, "recovery-process.txt"), log);
        Assert.That(process.ExitCode, Is.Zero, log);
    }

    private static string FindRepository()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AlgoTrader.sln")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository not found.");
    }
}
