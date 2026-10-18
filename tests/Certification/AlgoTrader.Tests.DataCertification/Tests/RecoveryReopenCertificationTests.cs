using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class RecoveryReopenCertificationTests
{
    [Test]
    public async Task RestoreBackup_ProductionPersistenceRestart_RereadsImmutableInputsAfterControlledCorruption()
    {
        var repository = FindRepository();
        var directory = Path.Combine(repository, "TestResults", "RecoveryReopen", Guid.NewGuid().ToString("N"));
        var options = SpecialistDatabaseOptions.Create(Path.Combine(directory, "original"));
        var provider = new SqliteSpecialistPersistenceProvider(options);
        await provider.InitializeAsync(CancellationToken.None);
        var published = DateTimeOffset.Parse("2008-09-15T20:00:00Z");
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            await provider.Resolve<IDocumentCollectionStore>(domain).InitializeAsync(CancellationToken.None);
            await new SqliteDocumentProvenanceStore(options.Connection(domain)).SaveCaptureAsync(new("capture-" + domain,
                "https://example.org/fixture", "https://example.org/fixture", published, 200, "text/plain", null, null,
                Encoding.UTF8.GetBytes("Immutable fixture: " + domain), true, null), CancellationToken.None);
        }
        var market = provider.Resolve<IMarketBarRepository>(PersistenceDomain.Risk);
        await market.UpsertAsync([new("SPY", published, 100, 100, 100, 100, 1, "Fixture")], CancellationToken.None);
        var macro = provider.Resolve<AlgoTrader.Persistence.Macro.IMacroSourceStore>(PersistenceDomain.Macro);
        await macro.SaveAsync("GDP", new(2008, 1, 1), 100, published, "Fixture", CancellationToken.None);
        var expectedMarket = (await market.ReadNativeObservationsAsync("SPY", DateTimeOffset.MinValue, DateTimeOffset.MaxValue,
            "HistoricalReconstruction", CancellationToken.None)).Single();
        var expectedMacro = (await macro.ReadVintagesAsync("GDP", DateTimeOffset.MaxValue, "HistoricalReconstruction", CancellationToken.None)).Single();
        var configuration = Path.Combine(directory, "configuration.json");
        await File.WriteAllTextAsync(configuration, JsonSerializer.Serialize(new
        {
            Databases = options.Paths.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value)
        }));
        SqliteConnection.ClearAllPools();
        var backup = Path.Combine(directory, "backup");
        await RunRecoveryAsync(repository, "backup", "--configuration", configuration, "--destination", backup, "--writers-stopped");
        var risk = options.Paths[PersistenceDomain.Risk];
        await using (var file = File.Open(risk, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            await file.WriteAsync(Encoding.ASCII.GetBytes("CONTROLLED-CORRUPTION"));
        }
        var corruptHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(risk)));
        var incident = Path.Combine(directory, "incident");

        await RunRecoveryAsync(repository, "incident", "--configuration", configuration, "--destination", incident,
            "--writers-stopped", "--incident-id", "controlled-header-fixture",
            "--notes", "Controlled header overwrite after a verified backup; no real host incident is asserted.");
        Assert.ThrowsAsync<InvalidDataException>(async () => await new SqliteSpecialistPersistenceProvider(options).InitializeAsync(CancellationToken.None));
        Assert.That(Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(risk))), Is.EqualTo(corruptHash));
        var restored = Path.Combine(directory, "restored");
        await RunRecoveryAsync(repository, "restore", "--backup", backup, "--destination", restored, "--rpo-seconds", "900", "--rto-seconds", "60");
        var restoredOptions = new SpecialistDatabaseOptions();
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            restoredOptions.Paths.Add(domain, Path.Combine(restored, "databases", domain + ".db"));
        }
        var stopwatch = Stopwatch.StartNew();
        var reopened = new SqliteSpecialistPersistenceProvider(restoredOptions);
        await reopened.InitializeAsync(CancellationToken.None);
        await new SqliteSpecialistPersistenceProvider(restoredOptions).InitializeAsync(CancellationToken.None);
        var actualMarket = await reopened.Resolve<INativeSourceVersionReader>(PersistenceDomain.Risk).GetMarketAsync(expectedMarket.VersionId, CancellationToken.None);
        var actualMacro = await reopened.Resolve<INativeSourceVersionReader>(PersistenceDomain.Macro).GetMacroAsync(expectedMacro.VersionId, CancellationToken.None);

        Assert.That(actualMarket, Is.EqualTo(expectedMarket));
        Assert.That(actualMacro, Is.EqualTo(expectedMacro));
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var capture = await new SqliteDocumentProvenanceStore(restoredOptions.Connection(domain)).GetCaptureAsync("capture-" + domain, CancellationToken.None);
            Assert.That(capture!.RawBytes, Is.EqualTo(Encoding.UTF8.GetBytes("Immutable fixture: " + domain)));
        }
        stopwatch.Stop();
        var evidence = Path.Combine(repository, "TestResults", "RecoveryReopen", "reopen.json");
        await File.WriteAllTextAsync(evidence, JsonSerializer.Serialize(new
        {
            Scope = "Synthetic controlled corruption and production persistence restart; not deployed-corpus or host-service qualification",
            Accepted = true, ProductionPersistenceInitializations = 2, NativeMarketVersionVerified = actualMarket.VersionId,
            NativeMacroVersionVerified = actualMacro.VersionId, RawCapturesVerified = 4, CorruptOriginalPreserved = true,
            RestartAndNativeVerificationSeconds = stopwatch.Elapsed.TotalSeconds,
            SourceSha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(repository,
                "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/RecoveryReopenCertificationTests.cs")))).ToLowerInvariant()
        }, new JsonSerializerOptions { WriteIndented = true }));
        TestContext.AddTestAttachment(evidence);
    }

    private static string FindRepository()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AlgoTrader.sln")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new DirectoryNotFoundException("Cannot locate recovery CLI.");
    }

    private static async Task RunRecoveryAsync(string repository, params string[] arguments)
    {
        var start = new ProcessStartInfo("python3") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(repository, "scripts", "manage-sqlite-recovery.py"));
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start recovery CLI.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            Assert.That(process.ExitCode, Is.Zero, await error + await output);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
