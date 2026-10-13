using System.Net;
using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Application;
using AlgoTrader.Host;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class ExternalDataHubWorkflowTests
{
    private SqliteTestDatabase _database = null!;
    private HttpClient _http = null!;
    private Mock<HttpMessageHandler> _handler = null!;
    private Mock<IMacroDataProvider> _macro = null!;
    private Mock<IFedRssDocumentSynchronizer> _fed = null!;
    private MarketHistorySynchronizer _market = null!;
    private AdoMarketBarRepository _bars = null!;
    private DataHubOptions _options = null!;
    private ExternalDataHub _hub = null!;
    private static readonly DateTimeOffset FirstRelease = new(2020, 2, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RevisionRelease = FirstRelease.AddMonths(1);
    private const string CountSnapshotsSql = "SELECT COUNT(*) FROM document_snapshots";
    private const string ReadSnapshotHashSql = "SELECT content_hash FROM document_snapshots LIMIT 1";

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(ExternalDataHubWorkflowTests));
        await using var context = new TradingDbContext(
            new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(_database.ConnectionString).Options);
        await DatabaseBootstrap.InitializeAsync(context, CancellationToken.None);
        var historical = new SqliteHistoricalStore(_database.ConnectionString);
        await historical.InitializeAsync();
        await new ResearchArchive(_database.ConnectionString).InitializeAsync(CancellationToken.None);

        _bars = new AdoMarketBarRepository(_database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        _market = new MarketHistorySynchronizer(_bars, historical, [], [], new DateOnly(2020, 1, 1),
            NullLogger<MarketHistorySynchronizer>.Instance);
        _macro = new Mock<IMacroDataProvider>();
        _macro.SetupGet(provider => provider.Name).Returns("FredAlfred");
        _macro.Setup(provider => provider.GetObservationsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<MacroDataObservation>());
        _fed = new Mock<IFedRssDocumentSynchronizer>();
        _fed.Setup(provider => provider.SynchronizeAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FedRssSyncReport(FirstRelease, FirstRelease, 1, 3, 2, 1, 0, []));
        _handler = new Mock<HttpMessageHandler>();
        SetNewsPayload("{\"articles\":[]}");
        _http = new HttpClient(_handler.Object);
        _options = new DataHubOptions { FredSeries = ["CPIAUCSL"], NewsQueries = ["policy rates"] };
        _hub = CreateHub([_macro.Object]);
        await _hub.InitializeAsync(_database.ConnectionString, CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        _http.Dispose();
        await _database.DisposeAsync();
    }

    [Test]
    public async Task SynchronizeAsync_ReplayedFeed_PreservesVintagesAndDeduplicatesNewsAndSnapshots()
    {
        var title = new string('A', 600);
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            articles = new[]
            {
                new { url = "https://example.org/policy", seendate = "20200101T120000Z", title, domain = "example.org" },
                new { url = "https://example.org/policy", seendate = "20200101T120000Z", title, domain = "example.org" },
                new { url = "http://example.org/unsafe", seendate = "20200101T120000Z", title, domain = "example.org" },
                new { url = "https://example.org/future", seendate = "99990101T120000Z", title, domain = "example.org" },
                new { url = "https://example.org/bad-date", seendate = "invalid", title, domain = "example.org" }
            }
        });
        SetNewsPayload(json);
        _macro.Setup(provider => provider.GetObservationsAsync("CPIAUCSL", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Observation(1.2, FirstRelease), Observation(1.3, RevisionRelease) });
        var controller = new MarketDataController(_hub, new DataHubConnection(_database.ConnectionString),
            new NewsCandidateStore(_database.ConnectionString), _bars, _market);

        var first = (DataSyncReport)((OkObjectResult)await controller.SynchronizeAsync(CancellationToken.None)).Value!;
        var replay = await _hub.SynchronizeAsync(_database.ConnectionString, CancellationToken.None);
        var vintageStore = new MacroVintageStore(_database.ConnectionString);
        var beforeRelease = await vintageStore.ReadAsync("CPIAUCSL", FirstRelease.AddTicks(-1), CancellationToken.None);
        var originalVintage = await vintageStore.ReadAsync("CPIAUCSL", FirstRelease, CancellationToken.None);
        var revisedVintage = await vintageStore.ReadAsync("CPIAUCSL", RevisionRelease, CancellationToken.None);
        var news = (IReadOnlyList<NewsCandidate>)((OkObjectResult)await controller.ReadNewsAsync(0, CancellationToken.None)).Value!;

        Assert.That(first.Errors, Is.Empty);
        Assert.That(first.MacroObservations, Is.EqualTo(2));
        Assert.That(first.NewsCandidates, Is.EqualTo(1));
        Assert.That(first.FedDocuments, Is.EqualTo(3));
        Assert.That(replay.MacroObservations, Is.Zero);
        Assert.That(replay.NewsCandidates, Is.Zero);
        Assert.That(beforeRelease, Is.Empty);
        Assert.That(originalVintage.Single().Value, Is.EqualTo(1.2));
        Assert.That(revisedVintage.Single().Value, Is.EqualTo(1.3));
        Assert.That(news, Has.Count.EqualTo(1));
        Assert.That(news[0].Title, Has.Length.EqualTo(500));
        Assert.That(news[0].Url, Is.EqualTo("https://example.org/policy"));
        await using var database = await _database.OpenConnectionAsync();
        await using var command = database.CreateCommand();
        command.CommandText = CountSnapshotsSql;
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = ReadSnapshotHashSql;
        Assert.That(await command.ExecuteScalarAsync(),
            Is.EqualTo(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(title[..500])))));
    }

    [Test]
    public async Task SynchronizeMacroAsync_OneSeriesFails_ContinuesWithOtherSeriesAndRedactsErrorMessage()
    {
        _options.FredSeries = ["BAD_SERIES", "CPIAUCSL"];
        _macro.Setup(provider => provider.GetObservationsAsync("BAD_SERIES", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("secret-api-key"));
        _macro.Setup(provider => provider.GetObservationsAsync("CPIAUCSL", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Observation(1.2, FirstRelease) });

        var report = await _hub.SynchronizeMacroAsync(_database.ConnectionString, CancellationToken.None);
        var persisted = await new MacroVintageStore(_database.ConnectionString)
            .ReadAsync("CPIAUCSL", RevisionRelease, CancellationToken.None);

        Assert.That(report.NewVintageRows, Is.EqualTo(1));
        Assert.That(persisted.Single().Value, Is.EqualTo(1.2));
        Assert.That(report.Errors, Is.EqualTo(new[] { "FredAlfred BAD_SERIES: HttpRequestException" }));
        _fed.Verify(provider => provider.SynchronizeAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SynchronizeMacroAsync_InvalidSecondRow_RollsBackWholeSeriesTransaction()
    {
        _macro.Setup(provider => provider.GetObservationsAsync("CPIAUCSL", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { Observation(1.2, FirstRelease), Observation(1.3, RevisionRelease) with { Source = null! } });

        var report = await _hub.SynchronizeMacroAsync(_database.ConnectionString, CancellationToken.None);
        var persisted = await new MacroVintageStore(_database.ConnectionString)
            .ReadAsync("CPIAUCSL", RevisionRelease, CancellationToken.None);

        Assert.That(report.NewVintageRows, Is.Zero);
        Assert.That(report.Errors, Has.Length.EqualTo(1));
        Assert.That(persisted, Is.Empty);
    }

    [Test]
    public async Task SynchronizeMacroAsync_CancelledProvider_ReleasesGateAndPreventsConcurrentSynchronization()
    {
        using var cancellation = new CancellationTokenSource();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _macro.Setup(provider => provider.GetObservationsAsync("CPIAUCSL", It.IsAny<CancellationToken>()))
            .Returns(async (string _, CancellationToken token) =>
            {
                started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, token);
                return Array.Empty<MacroDataObservation>();
            });
        var running = _hub.SynchronizeMacroAsync(_database.ConnectionString, cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.ThrowsAsync<InvalidOperationException>(() => _hub.SynchronizeAsync(_database.ConnectionString, CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => _hub.SynchronizeMacroAsync(_database.ConnectionString, CancellationToken.None));
        cancellation.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(async () => await running);
        _macro.Setup(provider => provider.GetObservationsAsync("CPIAUCSL", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<MacroDataObservation>());
        var next = await _hub.SynchronizeMacroAsync(_database.ConnectionString, CancellationToken.None);

        Assert.That(next.Errors, Is.Empty);
        Assert.That(next.NewVintageRows, Is.Zero);
    }

    [TestCase("{}")]
    [TestCase("{\"articles\":{}}")]
    [TestCase("{\"articles\":[{\"url\":42},{\"url\":\"https://example.org/a\",\"seendate\":null}]}")]
    public async Task SynchronizeAsync_MissingOrInvalidNewsFields_SkipsCandidates(string payload)
    {
        SetNewsPayload(payload);

        var report = await _hub.SynchronizeAsync(_database.ConnectionString, CancellationToken.None);

        Assert.That(report.NewsCandidates, Is.Zero);
        Assert.That(report.Errors, Is.Empty);
    }

    [Test]
    public async Task SynchronizeAsync_OversizedNewsAndFailedFedFeed_IsolatesFailures()
    {
        _handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns(() =>
            {
                var content = new StringContent("{}");
                content.Headers.ContentLength = 2_000_001;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            });
        _fed.Setup(provider => provider.SynchronizeAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("secret-api-key"));

        var report = await _hub.SynchronizeAsync(_database.ConnectionString, CancellationToken.None);

        Assert.That(report.NewsCandidates, Is.Zero);
        Assert.That(report.FedDocuments, Is.Zero);
        Assert.That(report.Errors, Has.Some.Contains("size cap"));
        Assert.That(report.Errors, Has.Some.EqualTo("Fed RSS: HttpRequestException"));
        Assert.That(string.Join(" ", report.Errors), Does.Not.Contain("secret-api-key"));
    }

    [Test]
    public void Constructor_MissingOrDuplicateProvider_RejectsAmbiguousConfiguration()
    {
        Assert.Throws<InvalidOperationException>(() => CreateHub([]));
        Assert.Throws<InvalidOperationException>(() => CreateHub([_macro.Object, _macro.Object]));
    }

    private ExternalDataHub CreateHub(IEnumerable<IMacroDataProvider> providers) =>
        new(_http, _options, providers, _market, _fed.Object, NullLogger<ExternalDataHub>.Instance);

    private static MacroDataObservation Observation(double value, DateTimeOffset available) =>
        new("CPIAUCSL", new DateOnly(2020, 1, 1), value, available, "FredAlfred");

    private void SetNewsPayload(string payload)
    {
        _handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns(() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload)
            }));
    }
}
