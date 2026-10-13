using AlgoTrader.Application;
using AlgoTrader.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class ResearchPipelineTests
{
    [Test]
    public async Task RunAsync_BudgetDeniedForSearch_ReturnsWithoutSearching()
    {
        var system = CreateSystem();
        system.Budget.Setup(budget => budget.ReserveAsync(
                "search", 0.01m, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        var report = await system.Pipeline.RunAsync(Mission(), CancellationToken.None);

        Assert.That(report.Searches, Is.Zero);
        Assert.That(report.Documents, Is.Zero);
        system.Search.Verify(search => search.SearchAsync(
            It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RunAsync_SearchFails_ReturnsFailureReportAndRetainsReservation()
    {
        var system = CreateSystem();
        system.Search.Setup(search => search.SearchAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("search unavailable"));

        var report = await system.Pipeline.RunAsync(Mission(), CancellationToken.None);

        Assert.That(report.Searches, Is.EqualTo(1));
        Assert.That(report.Documents, Is.Zero);
        system.Budget.Verify(budget => budget.SettleAsync(
            It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RunAsync_ValidDocument_SavesExtractionAndClampsSearchCount()
    {
        var system = CreateSystem();
        system.Search.Setup(search => search.SearchAsync(
                "interest rates", 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new WebHit("Inflation outlook", "https://example.org/article", null) });
        system.Fetcher.Setup(fetcher => fetcher.FetchTextAsync(
                "https://example.org/article", It.IsAny<CancellationToken>()))
            .ReturnsAsync("Inflation rose as interest rates increased.");

        var report = await system.Pipeline.RunAsync(
            new ResearchMission("macro", "interest rates", MaxResults: 100),
            CancellationToken.None);

        Assert.That(report.Searches, Is.EqualTo(1));
        Assert.That(report.Documents, Is.EqualTo(1));
        Assert.That(report.Extracted, Is.EqualTo(1));
        Assert.That(report.Skipped, Is.Zero);
        system.Repository.Verify(repository => repository.SaveDocumentAsync(
            It.Is<SourceDocument>(document => document.Mission == "macro" && document.Sha256.Length == 64),
            It.IsAny<CancellationToken>()), Times.Once);
        system.Repository.Verify(repository => repository.SaveSignalAsync(
            It.Is<SignalRecord>(signal => signal.Model == "test-model" && signal.Json == "{\"ok\":true}"),
            It.IsAny<CancellationToken>()), Times.Once);
        system.Sink.Verify(sink => sink.SaveAsync(
            It.IsAny<SourceDocument>(), "test-model", "{\"ok\":true}", It.IsAny<CancellationToken>()), Times.Once);
        system.Budget.Verify(budget => budget.SettleAsync(
            "reservation", 0.01m, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task RunAsync_ExistingSignal_SkipsReanalysis()
    {
        var system = CreateSystem();
        AddSearchHit(system);
        system.Repository.Setup(repository => repository.HasSignalAsync(
                It.IsAny<string>(), "test-model", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var report = await system.Pipeline.RunAsync(Mission(), CancellationToken.None);

        Assert.That(report.Documents, Is.EqualTo(1));
        Assert.That(report.Skipped, Is.EqualTo(1));
        Assert.That(report.Extracted, Is.Zero);
        system.Extractor.Verify(extractor => extractor.ExtractAsync(
            It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RunAsync_InvalidUrl_IsCountedAsSkippedWithoutAiCall()
    {
        var system = CreateSystem();
        system.Search.Setup(search => search.SearchAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new WebHit("Inflation", "http://example.org/article", null) });
        system.Fetcher.Setup(fetcher => fetcher.FetchTextAsync(
                "http://example.org/article", It.IsAny<CancellationToken>()))
            .ReturnsAsync("Inflation is rising.");

        var report = await system.Pipeline.RunAsync(Mission(), CancellationToken.None);

        Assert.That(report.Skipped, Is.EqualTo(1));
        Assert.That(report.Extracted, Is.Zero);
        system.Extractor.Verify(extractor => extractor.ExtractAsync(
            It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RunAsync_EmptyFetchedText_IsIgnoredAndProcessingContinues()
    {
        var system = CreateSystem();
        system.Search.Setup(search => search.SearchAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new WebHit("Empty", "https://example.org/empty", null),
                new WebHit("Valid", "https://example.org/valid", null)
            });
        system.Fetcher.Setup(fetcher => fetcher.FetchTextAsync(
                "https://example.org/empty", It.IsAny<CancellationToken>()))
            .ReturnsAsync(" ");
        system.Fetcher.Setup(fetcher => fetcher.FetchTextAsync(
                "https://example.org/valid", It.IsAny<CancellationToken>()))
            .ReturnsAsync("Inflation rose as interest rates increased.");

        var report = await system.Pipeline.RunAsync(Mission(), CancellationToken.None);

        Assert.That(report.Documents, Is.EqualTo(2));
        Assert.That(report.Extracted, Is.EqualTo(1));
    }

    [Test]
    public async Task RunAsync_FetchFailure_IsIsolatedAndNextHitIsProcessed()
    {
        var system = CreateSystem();
        system.Search.Setup(search => search.SearchAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[]
            {
                new WebHit("Failing", "https://example.org/failing", null),
                new WebHit("Valid", "https://example.org/valid", null)
            });
        system.Fetcher.Setup(fetcher => fetcher.FetchTextAsync(
                "https://example.org/failing", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("temporary"));
        system.Fetcher.Setup(fetcher => fetcher.FetchTextAsync(
                "https://example.org/valid", It.IsAny<CancellationToken>()))
            .ReturnsAsync("Inflation rose as interest rates increased.");

        var report = await system.Pipeline.RunAsync(Mission(), CancellationToken.None);

        Assert.That(report.Documents, Is.EqualTo(2));
        Assert.That(report.Extracted, Is.EqualTo(1));
    }

    [Test]
    public async Task RunAsync_AiBudgetDenied_StopsAfterCurrentDocumentWithoutSavingSignal()
    {
        var system = CreateSystem();
        AddSearchHit(system);
        system.Budget.SetupSequence(budget => budget.ReserveAsync(
                It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("search-reservation")
            .ReturnsAsync((string?)null);

        var report = await system.Pipeline.RunAsync(Mission(), CancellationToken.None);

        Assert.That(report.Documents, Is.EqualTo(1));
        Assert.That(report.Extracted, Is.Zero);
        system.Repository.Verify(repository => repository.SaveSignalAsync(
            It.IsAny<SignalRecord>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static (
        ResearchPipeline Pipeline,
        Mock<IWebSearch> Search,
        Mock<IWebDocumentFetcher> Fetcher,
        Mock<IRepository> Repository,
        Mock<IBudgetGuard> Budget,
        Mock<IAnalyzedDocumentSink> Sink,
        Mock<IAiExtractor> Extractor,
        Mock<IMonthlyDocumentQuota> Quota,
        Mock<IExtractionCache> Cache) CreateSystem()
    {
        var search = new Mock<IWebSearch>();
        search.SetupGet(value => value.MaximumCostUsd).Returns(0.01m);
        search.Setup(value => value.SearchAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<WebHit>());

        var fetcher = new Mock<IWebDocumentFetcher>();
        var repository = new Mock<IRepository>();
        repository.Setup(value => value.SaveDocumentAsync(
                It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        repository.Setup(value => value.FindDocumentAsync(
                It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((SourceDocument?)null);
        repository.Setup(value => value.HasSignalAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var budget = new Mock<IBudgetGuard>();
        budget.Setup(value => value.ReserveAsync(
                It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("reservation");
        budget.Setup(value => value.SettleAsync(
                It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var extractor = new Mock<IAiExtractor>();
        extractor.SetupGet(value => value.Version).Returns("test-model");
        extractor.Setup(value => value.MaximumCostUsd(It.IsAny<SourceDocument>())).Returns(0.02m);
        extractor.Setup(value => value.ExtractAsync(
                It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(("{\"ok\":true}", 0.01m));

        var quota = new Mock<IMonthlyDocumentQuota>();
        quota.Setup(value => value.TryReserveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var cache = new Mock<IExtractionCache>();
        cache.Setup(value => value.FindAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        cache.Setup(value => value.SaveAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sink = new Mock<IAnalyzedDocumentSink>();
        sink.Setup(value => value.SaveAsync(
                It.IsAny<SourceDocument>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var analysis = new DocumentAnalysisService(extractor.Object, budget.Object, quota.Object, cache.Object);
        var filter = new DocumentPreFilter(new DocumentFilterOptions
        {
            ExplorationPercent = 0,
            MinimumCharacters = 5,
            MaximumCharacters = 1000,
            MinimumRelevantTerms = 1,
            RelevantTerms = new[] { "inflation" }
        });
        var pipeline = new ResearchPipeline(
            search.Object,
            fetcher.Object,
            analysis,
            repository.Object,
            budget.Object,
            filter,
            sink.Object,
            NullLogger<ResearchPipeline>.Instance);

        return (pipeline, search, fetcher, repository, budget, sink, extractor, quota, cache);
    }

    private static void AddSearchHit(
        (ResearchPipeline Pipeline, Mock<IWebSearch> Search, Mock<IWebDocumentFetcher> Fetcher,
            Mock<IRepository> Repository, Mock<IBudgetGuard> Budget, Mock<IAnalyzedDocumentSink> Sink,
            Mock<IAiExtractor> Extractor, Mock<IMonthlyDocumentQuota> Quota, Mock<IExtractionCache> Cache) system)
    {
        system.Search.Setup(search => search.SearchAsync(
                It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new WebHit("Inflation outlook", "https://example.org/article", null) });
        system.Fetcher.Setup(fetcher => fetcher.FetchTextAsync(
                "https://example.org/article", It.IsAny<CancellationToken>()))
            .ReturnsAsync("Inflation rose as interest rates increased.");
    }

    private static ResearchMission Mission() => new("macro", "interest rates", 5);
}
