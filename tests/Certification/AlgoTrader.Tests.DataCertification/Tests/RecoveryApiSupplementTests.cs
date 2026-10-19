using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("QuantSupplement")]
[Category("Offline")]
[NonParallelizable]
public sealed class RecoveryApiSupplementTests
{
    [Test]
    [Property("Requirement", "DBR-114")]
    public async Task RestoreBackup_CorruptionThenHttpRestart_RetainsNativeVersionsAndDetectsTamperedBackupAsync()
    {
        // Arrange: four production stores, immutable native market input, an actual loopback HTTP read.
        var repository = FindRepository();
        var directory = Path.Combine(repository, "TestResults", "QuantSupplementRecovery", Guid.NewGuid().ToString("N"));
        var options = SpecialistDatabaseOptions.Create(Path.Combine(directory, "original"));
        var provider = new SqliteSpecialistPersistenceProvider(options);
        await provider.InitializeAsync(CancellationToken.None);
        var market = provider.Resolve<IMarketBarRepository>(PersistenceDomain.Risk);
        var date = new DateTimeOffset(2020, 3, 12, 20, 0, 0, TimeSpan.Zero);
        await market.UpsertAsync([new("SPY", date, 100, 102, 98, 100, 1000, "Fixture")], CancellationToken.None);
        var expected = (await market.ReadNativeObservationsAsync("SPY", date, date, "HistoricalReconstruction", CancellationToken.None)).Single();
        var before = await ReadThroughHttpAsync(provider, expected.VersionId);
        var configuration = Path.Combine(directory, "configuration.json");
        await File.WriteAllTextAsync(configuration, JsonSerializer.Serialize(new
        {
            Databases = options.Paths.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value)
        }));
        SqliteConnection.ClearAllPools();
        var backup = Path.Combine(directory, "backup");
        Assert.That(await RunRecoveryAsync(repository, "backup", "--configuration", configuration, "--destination", backup,
            "--writers-stopped"), Is.Zero);
        var risk = options.Paths[PersistenceDomain.Risk];
        await using (var file = File.Open(risk, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            await file.WriteAsync(Encoding.ASCII.GetBytes("CONTROLLED-CORRUPTION"));
        }
        var corruptHash = SHA256.HashData(await File.ReadAllBytesAsync(risk));
        Assert.ThrowsAsync<InvalidDataException>(() => new SqliteSpecialistPersistenceProvider(options).InitializeAsync(CancellationToken.None));
        var restored = Path.Combine(directory, "restored");
        var watch = Stopwatch.StartNew();

        // Act: restore is to a new directory; a fresh HTTP app reads through freshly initialized persistence.
        Assert.That(await RunRecoveryAsync(repository, "restore", "--backup", backup, "--destination", restored,
            "--rpo-seconds", "900", "--rto-seconds", "60"), Is.Zero);
        var restoredOptions = new SpecialistDatabaseOptions();
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            restoredOptions.Paths.Add(domain, Path.Combine(restored, "databases", domain + ".db"));
        }
        var reopened = new SqliteSpecialistPersistenceProvider(restoredOptions);
        await reopened.InitializeAsync(CancellationToken.None);
        var after = await ReadThroughHttpAsync(reopened, expected.VersionId);
        watch.Stop();

        // Assert: exact HTTP payload comparison includes native source identity/value/availability/hash.
        Assert.That(after, Is.EqualTo(before));
        Assert.That(after, Does.Contain(expected.VersionId));
        Assert.That(SHA256.HashData(await File.ReadAllBytesAsync(risk)), Is.EqualTo(corruptHash));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(60)));
        var backupRisk = Path.Combine(backup, "databases", "Risk.db");
        Assert.That(File.Exists(backupRisk), Is.True);
        await using (var file = File.Open(backupRisk, FileMode.Open, FileAccess.Write, FileShare.None))
        {
            await file.WriteAsync(Encoding.ASCII.GetBytes("TAMPERED-BACKUP"));
        }
        Assert.That(await RunRecoveryAsync(repository, "restore", "--backup", backup, "--destination",
            Path.Combine(directory, "rejected"), "--rpo-seconds", "900", "--rto-seconds", "60"), Is.Not.Zero);
        TestContext.Out.WriteLine($"restore_and_http_restart_seconds={watch.Elapsed.TotalSeconds:F6}; preserved_native_version={expected.VersionId}; tampered_backup_rejected=true; scope=synthetic-production-persistence-and-http-harness-not-deployed-host");
    }

    private static async Task<string> ReadThroughHttpAsync(SqliteSpecialistPersistenceProvider provider, string versionId)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.MapGet("/native", async () => Results.Json(await provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.Risk)
            .GetMarketAsync(versionId, CancellationToken.None)));
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.Single()
                ?? throw new AssertionException("Missing loopback listening address.");
            using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) };
            using var response = await client.GetAsync("/native");
            Assert.That(response.IsSuccessStatusCode, Is.True);
            return await response.Content.ReadAsStringAsync();
        }
        finally
        {
            await app.StopAsync();
        }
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

    private static async Task<int> RunRecoveryAsync(string repository, params string[] arguments)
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
            TestContext.Out.WriteLine(await output + await error);
            return process.ExitCode;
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
