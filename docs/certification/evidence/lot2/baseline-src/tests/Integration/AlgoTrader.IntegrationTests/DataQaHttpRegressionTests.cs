using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.Host;
using AlgoTrader.Hosting;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class DataQaHttpRegressionTests
{
    [Test]
    public async Task UpsertBarsAsync_AdjustedClose_RoundTripsAndLegacyRequestStillWorks()
    {
        await using var database = SqliteTestDatabase.Create($"AdjustedHttp/{Guid.NewGuid():N}");
        await using var app = await StartAsync(database.DatabasePath);
        using var client = Client(app);
        var at = new DateTimeOffset(1900, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var payload = new { symbol = "ADJ", timestampUtc = at, open = 100, high = 102, low = 99,
            close = 101, volume = 1000, provider = "QA", adjustedClose = 50,
            adjustedCloseBasis = "SplitAndDividendAdjusted" };

        using var written = await client.PostAsJsonAsync("/api/market/bars/bulk", new[] { payload });
        using var read = await client.GetAsync("/api/market/bars/ADJ?from=1900-01-01&to=1900-01-03");
        var rows = await read.Content.ReadFromJsonAsync<JsonElement>();

        Assert.That(written.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(rows[0].GetProperty("close").GetDouble(), Is.EqualTo(101));
        Assert.That(rows[0].GetProperty("adjustedClose").GetDouble(), Is.EqualTo(50));
        Assert.That(rows[0].GetProperty("adjustedCloseBasis").GetString(), Is.EqualTo("SplitAndDividendAdjusted"));

        using var legacy = await client.PostAsJsonAsync("/api/market/bars/bulk", new[] { Bar(at) });
        Assert.That(legacy.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task UpsertBarsAsync_ReplayCorrectionAndDuplicateInputs_ReportsCanonicalChangesAndPreservesRevisions()
    {
        await using var database = SqliteTestDatabase.Create($"BulkCounters/{Guid.NewGuid():N}");
        await using var app = await StartAsync(database.DatabasePath);
        using var client = Client(app);
        var original = Bar(DateTimeOffset.UtcNow.AddDays(-2));
        var corrected = original with { High = 102, Close = 101 };
        var batches = new[] { new[] { original, original }, new[] { original }, new[] { corrected }, new[] { corrected }, new[] { original }, Array.Empty<MarketBarInput>() };
        var expected = new[] { (1, 0, 1), (0, 0, 1), (0, 1, 0), (0, 0, 1), (0, 1, 0), (0, 0, 0) };

        for (var index = 0; index < batches.Length; index++)
        {
            using var response = await client.PostAsJsonAsync("/api/market/bars/bulk", batches[index]);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(result.GetProperty("inserted").GetInt32(), Is.EqualTo(expected[index].Item1));
            Assert.That(result.GetProperty("updated").GetInt32(), Is.EqualTo(expected[index].Item2));
            Assert.That(result.GetProperty("unchanged").GetInt32(), Is.EqualTo(expected[index].Item3));
            Assert.That(result.GetProperty("affected").GetInt32(), Is.EqualTo(expected[index].Item1 + expected[index].Item2));
        }
        var repository = app.Services.GetRequiredService<IMarketBarRepository>();
        var revisions = await repository.ReadRevisionsAsync("QA", DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.That(revisions.Select(r => r.Bar.Close), Is.EqualTo(new[] { 100d, 101d, 100d }));
        Assert.That(await repository.ReadAsync("QA", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 10, CancellationToken.None), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task WriteBarsAsync_FutureObservationInMixedBatch_RejectsWholeBatch()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create($"FutureBars/{Guid.NewGuid():N}");
        await using var app = await StartAsync(database.DatabasePath);
        var repository = app.Services.GetRequiredService<IMarketBarRepository>();
        var valid = Bar(DateTimeOffset.UtcNow.AddDays(-2));

        // Act / Assert
        Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync([valid, Bar(new(2099, 1, 1, 0, 0, 0, TimeSpan.Zero))], CancellationToken.None));
        Assert.That(await repository.ReadAsync("QA", DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 10, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task Request_InvalidInput_ReturnsClientErrorsAndRemainsUsable()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create($"ClientErrors/{Guid.NewGuid():N}");
        await using var app = await StartAsync(database.DatabasePath);
        using var client = Client(app);
        var valid = Bar(DateTimeOffset.UtcNow.AddDays(-2));

        // Act / Assert
        using var reversed = await client.GetAsync("/api/market/bars/QA?from=2025-02-01&to=2025-01-01");
        Assert.That(reversed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        foreach (var bar in new[] { valid with { Close = -1 }, valid with { Adjustment = "Unknown" }, Bar(new(2099, 1, 1, 0, 0, 0, TimeSpan.Zero)) })
        {
            using var rejected = await client.PostAsJsonAsync("/api/market/bars/bulk", new[] { bar });
            Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
        using var overflow = await client.PostAsJsonAsync("/api/market/bars/bulk", Enumerable.Repeat(valid, 100001).ToArray());
        Assert.That(overflow.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
        foreach (var year in new[] { 1935, 2099 })
        {
            using var rejected = await client.PostAsync("/api/fed/backfill?startYear=" + year, null);
            Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
        using var accepted = await client.PostAsJsonAsync("/api/market/bars/bulk", new[] { valid });
        Assert.That(accepted.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ReadBarsAsync_DateOnlyAndExplicitUtc_HaveSameBoundaries()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create($"DateBinding/{Guid.NewGuid():N}");
        await using var app = await StartAsync(database.DatabasePath);
        using var client = Client(app);
        await app.Services.GetRequiredService<IMarketBarRepository>().UpsertAsync([Bar(new(2020, 3, 29, 23, 59, 59, TimeSpan.Zero))], CancellationToken.None);

        // Act
        var dates = await client.GetFromJsonAsync<MarketBarInput[]>("/api/market/bars/QA?from=2020-03-29&to=2020-03-30");
        var utc = await client.GetFromJsonAsync<MarketBarInput[]>("/api/market/bars/QA?from=2020-03-29T00:00:00Z&to=2020-03-30T00:00:00Z");
        using var ambiguous = await client.GetAsync("/api/market/bars/QA?from=2020-03-29T00:00:00&to=2020-03-30T00:00:00");

        // Assert
        Assert.That(dates, Has.Length.EqualTo(1));
        Assert.That(dates, Is.EqualTo(utc));
        Assert.That(ambiguous.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [TestCase(PersistenceDomain.Risk, "MarketBars")]
    [TestCase(PersistenceDomain.Macro, "macro_source_versions")]
    [TestCase(PersistenceDomain.News, "news_event_versions")]
    [TestCase(PersistenceDomain.Equity, "equity_filing_versions")]
    public async Task Readiness_SelectedStoreUnavailable_Returns503AndRecoversAfterRestore(PersistenceDomain domain, string table)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create($"Readiness/{Guid.NewGuid():N}");
        await using var app = await StartAsync(database.DatabasePath);
        using var client = Client(app);
        var connectionString = app.Services.GetRequiredService<SpecialistDatabaseOptions>().Connection(domain);
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE " + table + " RENAME TO qa_offline";
        await command.ExecuteNonQueryAsync();

        // Act / Assert
        try
        {
            using var unavailable = await client.GetAsync("/health/ready");
            Assert.That(unavailable.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        }
        finally
        {
            command.CommandText = "ALTER TABLE qa_offline RENAME TO " + table;
            await command.ExecuteNonQueryAsync();
        }
        using var recovered = await client.GetAsync("/health/ready");
        Assert.That(recovered.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task BootstrapMarketHistoryAsync_ConcurrentRequest_ReturnsConflictThenAllowsNextRun()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create($"BusyBootstrap/{Guid.NewGuid():N}");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<MarketBarInput>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Mock<IMarketHistoryProvider>();
        provider.SetupGet(value => value.Name).Returns("TwelveData");
        provider.Setup(value => value.GetDailyBarsAsync(It.IsAny<MarketHistoryRequest>(), It.IsAny<CancellationToken>()))
            .Returns(() => { entered.TrySetResult(); return release.Task; });
        await using var app = await StartAsync(database.DatabasePath, provider.Object);
        using var client = Client(app);
        var first = client.PostAsync("/api/data/market/bootstrap", null);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Act / Assert
        try
        {
            using var busy = await client.PostAsync("/api/data/market/bootstrap", null);
            Assert.That(busy.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        }
        finally
        {
            release.TrySetResult([]);
        }
        using var completed = await first;
        Assert.That(completed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var next = await client.PostAsync("/api/data/market/bootstrap", null);
        Assert.That(next.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    private static MarketBarInput Bar(DateTimeOffset timestamp) => new("QA", timestamp, 100, 100, 100, 100, 1, "Fixture");

    private static async Task<WebApplication> StartAsync(string path, IMarketHistoryProvider? provider = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = Path.GetDirectoryName(path) });
        builder.Configuration["Research:DatabasePath"] = path;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        builder.Configuration["ALGOTRADER_ADMIN_TOKEN"] = "qa-test-token";
        builder.Services.AddSingleton(new BusinessApplicationSelection(BusinessApplication.Data));
        await HostServiceRegistration.RegisterAsync(builder);
        if (provider is not null)
        {
            builder.Services.RemoveAll<IMarketHistoryProvider>();
            builder.Services.AddSingleton(provider);
        }
        var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);
        HostApplicationPipeline.Configure(app);
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        return app;
    }

    private static HttpClient Client(WebApplication app)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("X-Admin-Token", "qa-test-token");
        return client;
    }
}
