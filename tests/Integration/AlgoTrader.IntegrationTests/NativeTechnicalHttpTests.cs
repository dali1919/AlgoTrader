using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using AlgoTrader.Host.Controllers;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Domain;
using AlgoTrader.Application.Ports;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using Microsoft.Extensions.DependencyInjection.Extensions;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class NativeTechnicalHttpTests
{
    private const string AdminToken = "native-technical-test-token";

    [Test]
    public async Task TrainAsync_EmptyNativeDatabase_RejectsWithoutInventingModel()
    {
        await using var database = SqliteTestDatabase.Create($"NativeTechnicalHttp/{Guid.NewGuid():N}");
        await using var app = await StartApplicationAsync(database.DatabasePath, "Production");
        using var client = CreateClient(app);
        client.DefaultRequestHeaders.Add("X-Admin-Token", AdminToken);

        using var response = await client.PostAsJsonAsync("/api/technical/models/train", new
        {
            Symbols = new[] { "SPX" }, From = "2020-01-01T00:00:00Z", DataThrough = "2025-01-01T00:00:00Z",
            CalibrationStart = "2023-01-01T00:00:00Z", ValidationStart = "2024-01-01T00:00:00Z",
            Horizons = new[] { new { Name = "Short", HorizonSessions = 5, Boundaries = new[] { -.03, -.01, .01, .03 } } },
            Algorithm = 0, TemporalMode = "HistoricalReconstruction"
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
        await app.StopAsync();
    }

    [TestCase(TechnicalMlAlgorithm.LogisticRegression)]
    [TestCase(TechnicalMlAlgorithm.LightGbm)]
    public async Task PredictAsync_NativeCollectionTrainingAndRestart_RetainsExactEvidence(TechnicalMlAlgorithm algorithm)
    {
        await using var database = SqliteTestDatabase.Create($"NativeTechnicalE2E/{Guid.NewGuid():N}");
        string originalJson;
        NativeTechnicalPredictionRequest request;
        var from = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using (var app = await StartApplicationAsync(database.DatabasePath, "Production", true))
        {
            using var client = CreateClient(app);
            using var unauthorized = await client.PostAsJsonAsync("/api/technical/predictions", new { });
            Assert.That(unauthorized.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            client.DefaultRequestHeaders.Add("X-Admin-Token", AdminToken);
            await SeedCalendarAsync(app, from);
            using var collected = await client.PostAsync("/api/data/market/bootstrap", null);
            Assert.That(collected.StatusCode, Is.EqualTo(HttpStatusCode.OK), await collected.Content.ReadAsStringAsync());
            Assert.That(app.Services.GetRequiredService<NativeTechnicalHistoryProvider>().Calls, Is.GreaterThan(0));
            var through = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero);
            var training = new NativeTechnicalTrainingRequest(["QA"], from, through,
                new(2023, 1, 1, 0, 0, 0, TimeSpan.Zero), new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
                TechnicalTrendProtocol.Defaults(), algorithm);

            var nativeInput = await app.Services.GetRequiredService<NativeTechnicalInputReader>().ReadAsync("QA", from, through,
                "HistoricalReconstruction", CancellationToken.None);
            Assert.That(nativeInput.Sources.Length, Is.GreaterThan(1000));
            var observedThrough = DateTimeOffset.UtcNow;
            var frozen = await app.Services.GetRequiredService<NativeTechnicalInputReader>().ReadAsync("QA", from, through,
                "HistoricalReconstruction", CancellationToken.None, observedThrough);
            Assert.That(frozen.KnownThrough, Is.EqualTo(observedThrough));
            using var trained = await client.PostAsJsonAsync("/api/technical/models/train", training);
            Assert.That(trained.StatusCode, Is.EqualTo(HttpStatusCode.OK), await trained.Content.ReadAsStringAsync());
            var metadata = await trained.Content.ReadFromJsonAsync<JsonElement>();
            var modelId = metadata.GetProperty("id").GetString()!;
            Assert.That(metadata.GetProperty("predictiveValidation").GetString(), Is.EqualTo("NotEstablished"));
            using var loaded = await client.GetAsync("/api/technical/models/" + modelId);
            loaded.EnsureSuccessStatusCode();
            var bundle = await loaded.Content.ReadFromJsonAsync<NativeTechnicalModel>();
            Assert.That(bundle!.ModelSet.Models.All(model => model.Id == TechnicalTrendModel.ComputeId(model)), Is.True);
            request = new("native-e2e", modelId, "QA", from, DateTimeOffset.UtcNow);
            using var predicted = await client.PostAsJsonAsync("/api/technical/predictions", request);
            Assert.That(predicted.StatusCode, Is.EqualTo(HttpStatusCode.OK), await predicted.Content.ReadAsStringAsync());
            originalJson = await predicted.Content.ReadAsStringAsync();
            var prediction = JsonSerializer.Deserialize<NativeTechnicalPrediction>(originalJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.That(prediction.Features.Features, Has.Length.EqualTo(50));
            Assert.That(prediction.Input.TemporalMode, Is.EqualTo("StrictObservedAsOf"));
            Assert.That(prediction.Input.Series.Bars.All(bar => !bar.VolumeQualified), Is.True);
            Assert.That(prediction.Input.Sources.All(row => row.RecordedAtUtc <= request.DecisionAt && row.Adjustment == "SplitAdjusted"), Is.True);
            Assert.That(prediction.Forecast.AsOf, Is.LessThanOrEqualTo(request.DecisionAt));
            Assert.That(prediction.Forecast.PredictiveValidation, Is.EqualTo("NotEstablished"));
            Assert.That(prediction.Forecast.Horizons, Has.Length.EqualTo(3));
            foreach (var horizon in prediction.Forecast.Horizons)
            {
                Assert.That(horizon.Probabilities, Has.Count.EqualTo(5));
                Assert.That(horizon.Probabilities.Values.All(value => double.IsFinite(value) && value >= 0 && value <= 1), Is.True);
                Assert.That(horizon.Probabilities.Values.Sum(), Is.EqualTo(1).Within(1e-9));
            }
            var revised = prediction.Input.Sources[^1];
            await app.Services.GetRequiredService<IMarketBarRepository>().UpsertAsync(
                [new("QA", revised.AvailableAtUtc, revised.Open, revised.High * 1.01, revised.Low, revised.Close, revised.Volume,
                    revised.Provider, revised.InstrumentId, revised.SourceProviderSymbol, revised.CatalogVersionId,
                    revised.Adjustment, revised.BarSize, CloseConvention: revised.CloseConvention)], CancellationToken.None);
            using var rebound = await client.PostAsJsonAsync("/api/technical/predictions", request with { Symbol = "OTHER" });
            Assert.That(rebound.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using var missing = await client.GetAsync("/api/technical/models/absent");
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            using var absent = await client.GetAsync("/api/technical/predictions/absent");
            Assert.That(absent.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var changedBasis = prediction.Input.Sources.Select(row => new MarketBarInput(row.Symbol, row.AvailableAtUtc,
                row.Open, row.High, row.Low, row.Close, row.Volume, row.Provider, row.InstrumentId, row.SourceProviderSymbol,
                row.CatalogVersionId, row.Adjustment, row.BarSize, CloseConvention: "ConsolidatedDaily")).ToArray();
            await app.Services.GetRequiredService<IMarketBarRepository>().UpsertAsync(changedBasis, CancellationToken.None);
            using var incompatible = await client.PostAsJsonAsync("/api/technical/predictions",
                request with { RequestId = "changed-basis", DecisionAt = DateTimeOffset.UtcNow });
            Assert.That(incompatible.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
            using var unavailableModel = await client.PostAsJsonAsync("/api/technical/predictions",
                request with { RequestId = "before-model", DecisionAt = from.AddDays(1) });
            Assert.That(unavailableModel.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(prediction.ModelTrainingTemporalMode, Is.EqualTo("HistoricalReconstruction"));
            var registry = await app.Services.GetRequiredService<IMlResearchStore>().ReadRegistryAsync();
            Assert.That(registry.CurrentId, Is.Null);
            Assert.That(registry.CandidateId, Is.EqualTo(modelId));
            await app.StopAsync();
        }
        await using (var restarted = await StartApplicationAsync(database.DatabasePath, "Production", true))
        {
            using var client = CreateClient(restarted);
            client.DefaultRequestHeaders.Add("X-Admin-Token", AdminToken);

            using var read = await client.GetAsync("/api/technical/predictions/native-e2e");
            using var replay = await client.PostAsJsonAsync("/api/technical/predictions", request);

            Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await read.Content.ReadAsStringAsync(), Is.EqualTo(originalJson));
            Assert.That(await replay.Content.ReadAsStringAsync(), Is.EqualTo(originalJson));
            await restarted.StopAsync();
        }
    }

    [TestCase("adjustment")]
    [TestCase("bar-size")]
    [TestCase("close-convention")]
    [TestCase("mixed-close-convention")]
    [TestCase("missing-calendar")]
    [TestCase("late-observation")]
    public async Task ReadAsync_UnqualifiedNativeWindow_RejectsPrediction(string defect)
    {
        await using var database = SqliteTestDatabase.Create($"NativeTechnicalBoundary/{Guid.NewGuid():N}");
        await using var app = await StartApplicationAsync(database.DatabasePath, "Production", true);
        var from = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        if (defect != "missing-calendar")
        {
            await SeedCalendarAsync(app, from);
        }
        await app.Services.GetRequiredService<MarketHistorySynchronizer>().SynchronizeAsync(CancellationToken.None);
        var reader = app.Services.GetRequiredService<NativeTechnicalInputReader>();
        var decision = DateTimeOffset.UtcNow;
        if (defect is "adjustment" or "bar-size" or "close-convention" or "mixed-close-convention")
        {
            var rows = await app.Services.GetRequiredService<IMarketObservationReader>().ReadObservationsAsync("QA", from, decision,
                "HistoricalReconstruction", CancellationToken.None);
            var row = rows[^1];
            var revised = new MarketBarInput(row.Symbol, row.AvailableAtUtc, row.Open, row.High, row.Low, row.Close, row.Volume,
                row.Provider, row.InstrumentId, row.SourceProviderSymbol, row.CatalogVersionId,
                defect == "adjustment" ? "Unspecified" : row.Adjustment, defect == "bar-size" ? "1h" : row.BarSize,
                CloseConvention: defect == "close-convention" ? null : defect == "mixed-close-convention" ? "PrimaryExchangeAuction" : row.CloseConvention);
            if (defect == "bar-size")
            {
                Assert.ThrowsAsync<ArgumentException>(async () => await app.Services.GetRequiredService<IMarketBarRepository>().UpsertAsync([revised], CancellationToken.None));
                await app.StopAsync();
                return;
            }
            await app.Services.GetRequiredService<IMarketBarRepository>().UpsertAsync([revised], CancellationToken.None);
            decision = DateTimeOffset.UtcNow;
        }
        if (defect == "late-observation")
        {
            decision = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        }

        Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadAsync("QA", from, decision, "StrictObservedAsOf", CancellationToken.None));
        await app.StopAsync();
    }

    [TestCase("future")]
    [TestCase("unknown-symbol")]
    [TestCase("mode")]
    [TestCase("reversed-window")]
    public async Task ReadAsync_InvalidDecisionScope_RejectsRequest(string defect)
    {
        await using var database = SqliteTestDatabase.Create($"NativeTechnicalScope/{Guid.NewGuid():N}");
        await using var app = await StartApplicationAsync(database.DatabasePath, "Production", true);
        var from = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var decision = defect == "future" ? DateTimeOffset.UtcNow.AddDays(1) : DateTimeOffset.UtcNow;
        var reader = app.Services.GetRequiredService<NativeTechnicalInputReader>();

        Assert.ThrowsAsync<ArgumentException>(async () => await reader.ReadAsync(defect == "unknown-symbol" ? "UNKNOWN" : "QA",
            defect == "reversed-window" ? decision : from, decision,
            defect == "mode" ? "InventedMode" : "HistoricalReconstruction", CancellationToken.None));
        await app.StopAsync();
    }

    [TestCase("duplicates")]
    [TestCase("chronology")]
    [TestCase("compute-budget")]
    [TestCase("duplicate-horizons")]
    public async Task TrainAsync_InvalidProtocol_RejectsBeforeFitting(string defect)
    {
        await using var database = SqliteTestDatabase.Create($"NativeTechnicalProtocol/{Guid.NewGuid():N}");
        await using var app = await StartApplicationAsync(database.DatabasePath, "Production", true);
        var protocols = TechnicalTrendProtocol.Defaults();
        if (defect == "compute-budget")
        {
            protocols[0] = protocols[0] with { HorizonSessions = 253 };
        }
        if (defect == "duplicate-horizons")
        {
            protocols = [protocols[0], protocols[0]];
        }
        var request = new NativeTechnicalTrainingRequest(defect == "duplicates" ? ["QA", "QA"] : ["QA"],
            new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), new(2025, 12, 31, 0, 0, 0, TimeSpan.Zero),
            new(2023, 1, 1, 0, 0, 0, TimeSpan.Zero), new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), protocols);
        if (defect == "chronology")
        {
            request = request with { ValidationStart = request.CalibrationStart };
        }

        Assert.ThrowsAsync<ArgumentException>(async () => await app.Services.GetRequiredService<NativeTechnicalPipeline>().TrainAsync(request, CancellationToken.None));
        await app.StopAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ReadAsync_ReconstructedCalendarPublication_UsesFrozenObservationCutoff(bool publishedAfterObservation)
    {
        await using var database = SqliteTestDatabase.Create($"NativeTechnicalCalendarVintage/{Guid.NewGuid():N}");
        await using var app = await StartApplicationAsync(database.DatabasePath, "Production", true);
        var from = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var decision = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var publishedAt = DateTimeOffset.UtcNow.AddMinutes(publishedAfterObservation ? 1 : -1);
        await SeedCalendarAsync(app, from, publishedAt);
        await app.Services.GetRequiredService<MarketHistorySynchronizer>().SynchronizeAsync(CancellationToken.None);
        var reader = app.Services.GetRequiredService<NativeTechnicalInputReader>();
        var observedThrough = DateTimeOffset.UtcNow;

        if (publishedAfterObservation)
        {
            Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadAsync("QA", from, decision,
                "HistoricalReconstruction", CancellationToken.None, observedThrough));
        }
        else
        {
            var input = await reader.ReadAsync("QA", from, decision, "HistoricalReconstruction", CancellationToken.None, observedThrough);

            Assert.That(input.KnownThrough, Is.EqualTo(observedThrough));
            Assert.That(input.DecisionAt, Is.EqualTo(decision));
            Assert.That(input.Sources, Is.Not.Empty);
            Assert.That(input.Sources.All(source => source.RecordedAtUtc > decision && source.RecordedAtUtc <= observedThrough), Is.True);
        }
        await app.StopAsync();
    }

    private static async Task SeedCalendarAsync(WebApplication app, DateTimeOffset from, DateTimeOffset? publishedAt = null)
    {
        var first = DateOnly.FromDateTime(from.UtcDateTime);
        var last = DateOnly.FromDateTime(DateTime.UtcNow);
        var days = Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(offset =>
        {
            var date = first.AddDays(offset);
            var at = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            return date == last || date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                ? new CalendarDay(date, null, null, "SyntheticWeekend") : new CalendarDay(date, at.AddHours(14), at.AddHours(21));
        }).ToArray();
        var evidence = new ReferenceSourceVintage("synthetic-calendar-source", "SyntheticTestOnly", "https://example.org/synthetic-calendar",
            publishedAt ?? from.AddDays(-1), publishedAt ?? from.AddDays(-1), new string('a', 64), first, last);
        await app.Services.GetRequiredService<ITradingCalendarStore>().SaveAsync(
            new("native-test-calendar", "TEST", "UTC", "SyntheticTestOnly", first, last, days, [evidence]), CancellationToken.None);
    }

    private static async Task<WebApplication> StartApplicationAsync(string databasePath, string environment, bool synthetic = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(DiscoveryController).Assembly.FullName,
            EnvironmentName = environment,
            ContentRootPath = Path.GetDirectoryName(databasePath)
        });
        builder.Configuration["Research:DatabasePath"] = databasePath;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        if (synthetic)
        {
            builder.Configuration["DataHub:InitialHistoryStart"] = "2020-01-01";
            builder.Configuration["DataHub:MarketDataProvider"] = "Synthetic";
            builder.Configuration["DataHub:Assets:0:Symbol"] = "QA";
            builder.Configuration["DataHub:Assets:0:Name"] = "Synthetic Test Only";
            builder.Configuration["DataHub:Assets:0:Currency"] = "USD";
            builder.Configuration["DataHub:Assets:0:Region"] = "US";
            builder.Configuration["DataHub:Assets:0:AssetClass"] = "Equity";
            builder.Configuration["DataHub:Assets:0:TradingCalendarId"] = "TEST";
            builder.Configuration["DataHub:Assets:0:ProviderSymbols:Synthetic"] = "QA";
        }
        await InvokeAsync("HostServiceRegistration", "RegisterAsync", builder);
        if (synthetic)
        {
            builder.Services.RemoveAll<IMarketHistoryProvider>();
            builder.Services.AddSingleton<NativeTechnicalHistoryProvider>();
            builder.Services.AddSingleton<IMarketHistoryProvider>(provider => provider.GetRequiredService<NativeTechnicalHistoryProvider>());
        }
        builder.Configuration["ALGOTRADER_ADMIN_TOKEN"] = AdminToken;
        var app = builder.Build();
        try
        {
            await InvokeAsync("HostApplicationInitializer", "InitializeAsync", app);
            GetEntryPoint("HostApplicationPipeline", "Configure").Invoke(null, [app]);
            app.Urls.Add("http://127.0.0.1:0");
            await app.StartAsync();
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()
            ?? throw new AssertionException("Host did not publish a listening address.");
        return new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()), Timeout = TimeSpan.FromMinutes(2) };
    }

    private static MethodInfo GetEntryPoint(string type, string method) =>
        typeof(AlgoTrader.Hosting.BusinessApplicationRunner).Assembly.GetType("AlgoTrader.Host." + type, throwOnError: true)!
            .GetMethod(method, BindingFlags.Public | BindingFlags.Static)
        ?? throw new AssertionException($"Missing host entry point {type}.{method}");

    private static async Task InvokeAsync(string type, string method, object argument)
    {
        var task = (Task)(GetEntryPoint(type, method).Invoke(null, [argument])
            ?? throw new AssertionException("Host entry point did not return a task."));
        await task;
    }
}
