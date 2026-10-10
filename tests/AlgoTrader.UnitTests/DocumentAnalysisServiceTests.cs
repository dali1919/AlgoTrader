using AlgoTrader.Application;
using AlgoTrader.Domain;
using Moq;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class DocumentAnalysisServiceTests
{
    [Test]
    public async Task AnalyzeAsync_CacheHit_ReturnsCachedResultWithoutChargingOrExtracting()
    {
        var system = CreateSystem();
        system.Cache.Setup(cache => cache.FindAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("cached-json");

        var result = await system.Service.AnalyzeAsync(Document(), CancellationToken.None);

        Assert.That(result, Is.EqualTo("cached-json"));
        system.Budget.Verify(budget => budget.ReserveAsync(
            It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()), Times.Never);
        system.Quota.Verify(quota => quota.TryReserveAsync(It.IsAny<CancellationToken>()), Times.Never);
        system.Extractor.Verify(extractor => extractor.ExtractAsync(
            It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task AnalyzeAsync_BudgetDenied_ReturnsNullWithoutReservingMonthlyQuota()
    {
        var system = CreateSystem();
        system.Budget.Setup(budget => budget.ReserveAsync(
                "ai", It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

        var result = await system.Service.AnalyzeAsync(Document(), CancellationToken.None);

        Assert.That(result, Is.Null);
        system.Quota.Verify(quota => quota.TryReserveAsync(It.IsAny<CancellationToken>()), Times.Never);
        system.Extractor.Verify(extractor => extractor.ExtractAsync(
            It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task AnalyzeAsync_QuotaDenied_ReleasesBudgetReservationAtZeroCost()
    {
        var system = CreateSystem();
        system.Quota.Setup(quota => quota.TryReserveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await system.Service.AnalyzeAsync(Document(), CancellationToken.None);

        Assert.That(result, Is.Null);
        system.Budget.Verify(budget => budget.SettleAsync(
            "reservation", 0, It.IsAny<CancellationToken>()), Times.Once);
        system.Extractor.Verify(extractor => extractor.ExtractAsync(
            It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task AnalyzeAsync_ExtractionSucceeds_SettlesActualCostAndCachesVersionedResult()
    {
        var system = CreateSystem();

        var result = await system.Service.AnalyzeAsync(Document(), CancellationToken.None);

        Assert.That(result, Is.EqualTo("{\"ok\":true}"));
        system.Budget.Verify(budget => budget.ReserveAsync(
            "ai", 0.02m, It.IsAny<CancellationToken>()), Times.Once);
        system.Budget.Verify(budget => budget.SettleAsync(
            "reservation", 0.01m, It.IsAny<CancellationToken>()), Times.Once);
        system.Cache.Verify(cache => cache.SaveAsync(
            It.IsAny<string>(), "{\"ok\":true}", "test-model", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task AnalyzeAsync_UnknownCostExtractionFailure_LeavesReservationUnsettledAndReleasesGate()
    {
        var system = CreateSystem();
        system.Extractor.Setup(extractor => extractor.ExtractAsync(
                It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("upstream failed"));

        Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await system.Service.AnalyzeAsync(Document(), CancellationToken.None);
        });

        system.Budget.Verify(budget => budget.SettleAsync(
            It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()), Times.Never);

        system.Cache.Setup(cache => cache.FindAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("subsequent-cache-hit");
        Assert.That(await system.Service.AnalyzeAsync(Document(), CancellationToken.None), Is.EqualTo("subsequent-cache-hit"));
    }

    [Test]
    public void AnalyzeAsync_CanceledWhileWaiting_ThrowsWithoutTouchingDependencies()
    {
        var system = CreateSystem();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
        {
            await system.Service.AnalyzeAsync(Document(), cancellation.Token);
        });

        system.Cache.Verify(cache => cache.FindAsync(
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static (
        DocumentAnalysisService Service,
        Mock<IAiExtractor> Extractor,
        Mock<IBudgetGuard> Budget,
        Mock<IMonthlyDocumentQuota> Quota,
        Mock<IExtractionCache> Cache) CreateSystem()
    {
        var extractor = new Mock<IAiExtractor>();
        extractor.SetupGet(value => value.Version).Returns("test-model");
        extractor.Setup(value => value.MaximumCostUsd(It.IsAny<SourceDocument>())).Returns(0.02m);
        extractor.Setup(value => value.ExtractAsync(
                It.IsAny<SourceDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(("{\"ok\":true}", 0.01m));

        var budget = new Mock<IBudgetGuard>();
        budget.Setup(value => value.ReserveAsync(
                "ai", It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("reservation");
        budget.Setup(value => value.SettleAsync(
                It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var quota = new Mock<IMonthlyDocumentQuota>();
        quota.Setup(value => value.TryReserveAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var cache = new Mock<IExtractionCache>();
        cache.Setup(value => value.FindAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        cache.Setup(value => value.SaveAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return (
            new DocumentAnalysisService(extractor.Object, budget.Object, quota.Object, cache.Object),
            extractor,
            budget,
            quota,
            cache);
    }

    private static SourceDocument Document() =>
        new("document-1", "mission", "Rates rise", "https://example.org/article", "Interest rates are rising.", DateTimeOffset.UtcNow, "hash");
}
