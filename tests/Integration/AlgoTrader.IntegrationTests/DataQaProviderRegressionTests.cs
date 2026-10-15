using System.Globalization;
using System.Net;
using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.WebUtilities;

namespace AlgoTrader.IntegrationTests;

public sealed class DataQaProviderRegressionTests
{
    [TestCase("1999-12-29")]
    [TestCase("2019-12-24")]
    [TestCase("2024-03-10")]
    public async Task GetDailyBarsAsync_ExclusiveProviderEnd_PreservesInclusiveRequestedDate(string date)
    {
        // Arrange
        var day = DateOnly.Parse(date, CultureInfo.InvariantCulture);
        using var http = new HttpClient(new SourceHttpResponseHandler(message =>
        {
            var query = QueryHelpers.ParseQuery(message.RequestUri!.Query);
            var end = DateOnly.Parse(query["end_date"].ToString(), CultureInfo.InvariantCulture);
            var values = end > day ? new[] { new { datetime = date, open = "100", high = "101", low = "99", close = "100", volume = "1" }, new { datetime = day.AddDays(1).ToString("yyyy-MM-dd"), open = "100", high = "101", low = "99", close = "100", volume = "1" } } : [];
            return Json(new { values });
        }));
        var provider = new TwelveDataMarketHistoryProvider(http, "fixture");

        // Act
        var bars = await provider.GetDailyBarsAsync(new([Asset("A")], day, day), CancellationToken.None);

        // Assert
        Assert.That(bars.Select(bar => DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime)), Is.EqualTo(new[] { day }));
    }

    [Test]
    public async Task GetDailyBarsAsync_AlpacaEndOfDayAndResponseClipping_PreservesOnlyRequestedSessions()
    {
        // Arrange
        var day = new DateOnly(2019, 12, 24);
        using var http = new HttpClient(new SourceHttpResponseHandler(message =>
        {
            var query = QueryHelpers.ParseQuery(message.RequestUri!.Query);
            var end = DateTimeOffset.Parse(query["end"].ToString(), CultureInfo.InvariantCulture);
            Assert.That(end, Is.GreaterThan(new DateTimeOffset(2019, 12, 24, 21, 0, 0, TimeSpan.Zero)));
            return Json(new { bars = new { A = new[] { new { t = "2019-12-24T05:00:00Z", o = 100, h = 100, l = 100, c = 100, v = 1 }, new { t = "2019-12-25T05:00:00Z", o = 100, h = 100, l = 100, c = 100, v = 1 } } } });
        }));

        // Act
        var bars = await new AlpacaMarketHistoryProvider(http, "fixture", "fixture").GetDailyBarsAsync(new([Asset("A")], day, day), CancellationToken.None);

        // Assert
        Assert.That(bars, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task GetObservationsAsync_MultiplePages_AdvancesByRawRowsIncludingMissingValues()
    {
        // Arrange
        var offsets = new List<int>();
        using var http = new HttpClient(new SourceHttpResponseHandler(message =>
        {
            var query = QueryHelpers.ParseQuery(message.RequestUri!.Query);
            var offset = query.TryGetValue("offset", out var value) ? int.Parse(value.ToString()) : 0;
            offsets.Add(offset);
            return Json(new { count = 3, offset, limit = 2, observations = offset == 0
                ? new[] { Observation("2020-01-01", "100"), Observation("2020-02-01", ".") }
                : new[] { Observation("2020-03-01", "102") } });
        }));

        // Act
        var rows = await new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None);

        // Assert
        Assert.That(offsets, Is.EqualTo(new[] { 0, 2 }));
        Assert.That(rows.Select(row => row.Value), Is.EqualTo(new[] { 100d, 102d }));
    }

    [TestCase("empty")]
    [TestCase("offset")]
    [TestCase("count")]
    public void GetObservationsAsync_BrokenPagination_FailsInsteadOfCertifyingPartialHistory(string fault)
    {
        // Arrange
        var calls = 0;
        using var http = new HttpClient(new SourceHttpResponseHandler(_ =>
        {
            calls++;
            return Json(new { count = calls > 1 && fault == "count" ? 3 : 2, offset = calls > 1 && fault != "offset" ? 1 : 0, limit = 1,
                observations = calls > 1 && fault == "empty" ? Array.Empty<object>() : new[] { Observation("2020-01-01", "100") } });
        }));

        // Act / Assert
        Assert.ThrowsAsync<InvalidDataException>(() => new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None));
        Assert.That(calls, Is.LessThanOrEqualTo(3));
    }

    [Test]
    public async Task GetObservationsAsync_VintageLimit_DiscoversAndBatchesActualVintageDates()
    {
        // Arrange
        var dates = Enumerable.Range(0, 2001).Select(day => new DateOnly(2000, 1, 1).AddDays(day).ToString("yyyy-MM-dd")).ToArray();
        var batches = new List<int>();
        using var http = new HttpClient(new SourceHttpResponseHandler(message =>
        {
            var query = QueryHelpers.ParseQuery(message.RequestUri!.Query);
            if (message.RequestUri.AbsolutePath.EndsWith("vintagedates", StringComparison.Ordinal))
            {
                return Json(new { count = dates.Length, offset = 0, limit = 10000, vintage_dates = dates });
            }
            if (!query.TryGetValue("vintage_dates", out var selected))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error_code\":400,\"error_message\":\"exceeds maximum number of vintage dates (2000)\"}") };
            }
            var batch = selected.ToString().Split(',');
            batches.Add(batch.Length);
            Assert.That(query["output_type"].ToString(), Is.EqualTo("1"));
            var observations = batch.Select(date => new { date = "1990-01-01", realtime_start = date, value = DateOnly.Parse(date).DayNumber.ToString(CultureInfo.InvariantCulture) }).ToArray();
            return Json(new { count = observations.Length, offset = 0, limit = 100000, observations });
        }));

        // Act
        var rows = await new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None);

        // Assert
        Assert.That(batches.Sum(), Is.EqualTo(2001));
        Assert.That(batches, Has.All.LessThanOrEqualTo(1000));
        Assert.That(rows, Has.Count.EqualTo(2001));
        Assert.That(rows.Select(row => row.AvailableAtUtc).Distinct().Count(), Is.EqualTo(2001));
    }

    [Test]
    public void GetObservationsAsync_MissingPaginationMetadata_RejectsUncertifiableHistory()
    {
        // Arrange
        using var http = new HttpClient(new SourceHttpResponseHandler(_ => Json(new { observations = new[] { Observation("2020-01-01", "100") } })));

        // Act / Assert
        Assert.ThrowsAsync<InvalidDataException>(() => new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None));
    }

    [TestCase(429)]
    [TestCase(503)]
    [TestCase(0)]
    public async Task GetObservationsAsync_TransientFailure_RetriesAndReturnsCompletePage(int status)
    {
        // Arrange
        var calls = 0;
        using var http = new HttpClient(new SourceHttpResponseHandler(_ =>
        {
            calls++;
            if (calls == 1)
            {
                if (status == 0)
                {
                    throw new HttpRequestException("Transient transport failure");
                }
                var response = new HttpResponseMessage((HttpStatusCode)status);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return response;
            }
            return Json(new { count = 1, offset = 0, limit = 100000, observations = new[] { Observation("2020-01-01", "100") } });
        }));

        // Act
        var rows = await new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None);

        // Assert
        Assert.That(calls, Is.EqualTo(2));
        Assert.That(rows.Single().Value, Is.EqualTo(100));
    }

    [Test]
    public void GetObservationsAsync_RepeatedTransientFailure_StopsAfterBoundedAttempts()
    {
        // Arrange
        var calls = 0;
        using var http = new HttpClient(new SourceHttpResponseHandler(_ =>
        {
            calls++;
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            return response;
        }));

        // Act / Assert
        Assert.ThrowsAsync<HttpRequestException>(() => new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None));
        Assert.That(calls, Is.EqualTo(3));
    }

    [Test]
    public void GetObservationsAsync_LongCoolingOffPeriod_DoesNotRetryEarly()
    {
        // Arrange
        var calls = 0;
        using var http = new HttpClient(new SourceHttpResponseHandler(_ =>
        {
            calls++;
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
            return response;
        }));

        // Act / Assert
        Assert.ThrowsAsync<HttpRequestException>(() => new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void GetObservationsAsync_CallerCancels_PropagatesWithoutRetry()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        using var http = new HttpClient(new SourceHttpResponseHandler(_ =>
        {
            calls++;
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        }));

        // Act / Assert
        Assert.CatchAsync<OperationCanceledException>(() => new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", cancellation.Token));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public async Task GetObservationsAsync_ClippedBatchBaseline_DoesNotInventUnchangedReleases()
    {
        // Arrange
        var dates = Enumerable.Range(0, 252).Select(index => new DateOnly(2000, 1, 1).AddDays(index).ToString("yyyy-MM-dd")).ToArray();
        using var http = new HttpClient(new SourceHttpResponseHandler(message =>
        {
            var query = QueryHelpers.ParseQuery(message.RequestUri!.Query);
            if (message.RequestUri.AbsolutePath.EndsWith("vintagedates", StringComparison.Ordinal))
            {
                return Json(new { count = dates.Length, offset = 0, limit = 10000, vintage_dates = dates });
            }
            if (!query.TryGetValue("vintage_dates", out var selected))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error_message\":\"maximum vintage dates exceeded\"}") };
            }
            var batch = selected.ToString().Split(',');
            var observations = batch.Length == 250
                ? new[] { new { date = "1990-01-01", realtime_start = dates[0], value = "100" }, new { date = "1990-01-01", realtime_start = dates[249], value = "101" } }
                : new[] { new { date = "1990-01-01", realtime_start = dates[250], value = "101" }, new { date = "1990-01-01", realtime_start = dates[251], value = "100" } };
            return Json(new { count = observations.Length, offset = 0, limit = 100000, observations });
        }));

        // Act
        var rows = await new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("GDP", CancellationToken.None);

        // Assert
        Assert.That(rows.Select(row => row.Value), Is.EqualTo(new[] { 100d, 101d, 100d }));
        Assert.That(rows.Last().AvailableAtUtc.Date, Is.EqualTo(DateTime.Parse(dates[251]).AddDays(1).Date));
    }

    [Test]
    public async Task GetObservationsAsync_SourcePredatesObservation_UsesConservativeEligibilityAndPreservesValue()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create("FredEarlyVintage");
        using var http = new HttpClient(new SourceHttpResponseHandler(_ => Json(new
        {
            count = 1, offset = 0, limit = 100000,
            observations = new[] { new { date = "2024-01-15", realtime_start = "2024-01-12", value = "13.25" } }
        })));
        var store = new SqliteDataHubStore(database.ConnectionString, database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);

        // Act
        var rows = await new FredAlfredMacroDataProvider(http, "fixture").GetObservationsAsync("VIXCLS", CancellationToken.None);
        await store.PersistMacroAsync(rows, CancellationToken.None);
        var reader = new SqliteMacroSourceStore(database.ConnectionString);

        // Assert
        Assert.That(rows.Single().Value, Is.EqualTo(13.25));
        Assert.That(rows.Single().AvailableAtUtc, Is.EqualTo(new DateTimeOffset(2024, 1, 15, 23, 59, 0, TimeSpan.Zero)));
        Assert.That(await reader.ReadVintagesAsync("VIXCLS", new(2024, 1, 14, 23, 59, 59, TimeSpan.Zero), "HistoricalReconstruction", CancellationToken.None), Is.Empty);
        Assert.That((await reader.ReadVintagesAsync("VIXCLS", new(2024, 1, 16, 0, 0, 0, TimeSpan.Zero), "HistoricalReconstruction", CancellationToken.None)).Single().Value, Is.EqualTo(13.25));
        Assert.That(await reader.ReadVintagesAsync("VIXCLS", new(2024, 1, 16, 0, 0, 0, TimeSpan.Zero), "StrictObservedAsOf", CancellationToken.None), Is.Empty);
    }

    private static object Observation(string vintage, string value) => new { date = "2019-01-01", realtime_start = vintage, value };

    private static MarketDataAsset Asset(string symbol) => new(symbol, symbol, "USD", "US", "ETF", new Dictionary<string, string> { ["TwelveData"] = symbol, ["Alpaca"] = symbol });

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) };
}
