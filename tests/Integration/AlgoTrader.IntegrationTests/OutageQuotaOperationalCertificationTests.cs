using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

[NonParallelizable]
public sealed class OutageQuotaOperationalCertificationTests
{
    [Test]
    [Property("Requirement", "DBR-100")]
    public async Task GetObservationsAsync_AlternatingOutagesQuotaFailuresCancellationAndRecovery_PreservesDurableProgress()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(OutageQuotaOperationalCertificationTests));
        var store = new SqliteMacroSourceStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await store.SaveAsync("GDP", new DateOnly(1999, 1, 1), 100, new DateTimeOffset(1999, 2, 1, 0, 0, 0, TimeSpan.Zero), "fixture", CancellationToken.None);
        var calls = 0;
        var watch = Stopwatch.StartNew();

        // Act
        for (var cycle = 0; cycle < 20; cycle++)
        {
            foreach (var (status, coolingSeconds, expectedAttempts) in new[]
            {
                (HttpStatusCode.ServiceUnavailable, 3600, 1),
                (HttpStatusCode.TooManyRequests, 3600, 1),
                (HttpStatusCode.ServiceUnavailable, 0, 3)
            })
            {
                var attempts = 0;
                using var http = new HttpClient(new CallbackHandler((_, _) =>
                {
                    attempts++;
                    calls++;
                    return Task.FromResult(new HttpResponseMessage(status)
                    {
                        Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(coolingSeconds)) }
                    });
                }));
                var before = await store.ReadVintagesAsync("GDP", DateTimeOffset.MaxValue, "HistoricalReconstruction", CancellationToken.None);
                var request = Stopwatch.StartNew();
                Assert.ThrowsAsync<HttpRequestException>(() => new FredAlfredMacroDataProvider(http, "synthetic-key").GetObservationsAsync("GDP", CancellationToken.None));
                Assert.That(attempts, Is.EqualTo(expectedAttempts), $"Cycle {cycle} {status}");
                Assert.That(request.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), "Long cooling periods must return failure rather than consume the worker indefinitely or retry early.");
                Assert.That(await store.ReadVintagesAsync("GDP", DateTimeOffset.MaxValue, "HistoricalReconstruction", CancellationToken.None), Is.EqualTo(before));
            }

            using (var cancellation = new CancellationTokenSource())
            {
                var attempts = 0;
                using var http = new HttpClient(new CallbackHandler((_, token) =>
                {
                    calls++;
                    attempts++;
                    cancellation.Cancel();
                    return Task.FromCanceled<HttpResponseMessage>(token);
                }));
                Assert.That(async () => await new FredAlfredMacroDataProvider(http, "synthetic-key").GetObservationsAsync("GDP", cancellation.Token), Throws.InstanceOf<OperationCanceledException>());
                Assert.That(attempts, Is.EqualTo(1));
            }

            var release = new DateOnly(2000, 2, 1).AddDays(cycle);
            using var recoveredHttp = new HttpClient(new CallbackHandler((_, _) =>
            {
                calls++;
                var json = System.Text.Json.JsonSerializer.Serialize(new
                {
                    count = 1, offset = 0, limit = 100000,
                    observations = new[] { new { date = "2000-01-01", realtime_start = release.ToString("yyyy-MM-dd"), value = (cycle + 101).ToString(System.Globalization.CultureInfo.InvariantCulture) } }
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }));
            var observations = await new FredAlfredMacroDataProvider(recoveredHttp, "synthetic-key").GetObservationsAsync("GDP", CancellationToken.None);
            foreach (var observation in observations)
            {
                await store.SaveAsync("GDP", observation.ObservationDate, observation.Value, observation.AvailableAtUtc, "fixture", CancellationToken.None);
            }
            store = new SqliteMacroSourceStore(database.ConnectionString);
            var retained = await store.ReadVintagesAsync("GDP", DateTimeOffset.MaxValue, "HistoricalReconstruction", CancellationToken.None);
            Assert.That(retained, Has.Length.EqualTo(cycle + 2));
            Assert.That(retained[0].Value, Is.EqualTo(100));
        }

        // Assert
        Assert.That(calls, Is.EqualTo(140));
        TestContext.Out.WriteLine($"cycles=20; announced_cooling_seconds=3600; outage_attempts=20; quota_attempts=20; transient_attempts=60; cancelled_attempts=20; recovery_attempts=20; total_attempts={calls}; retained_vintages=21; elapsed_seconds={watch.Elapsed.TotalSeconds:F6}");
    }

    private sealed class CallbackHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => callback(request, cancellationToken);
    }
}

