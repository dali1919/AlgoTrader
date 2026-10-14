using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Quant;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class HostHttpWorkflowIntegrationTests
{
    private const string AdminToken = "integration-admin-token";
    private static readonly DateTimeOffset EventDate = new(2020, 1, 2, 0, 0, 0, TimeSpan.Zero);

    [TestCase("Production")]
    [TestCase("Development")]
    public async Task StartAsync_AuthenticatedWorkflowAndRestart_PreservesDataAndReportsReadiness(string environment)
    {
        await using var database = SqliteTestDatabase.Create($"HostHttp/{Guid.NewGuid():N}");
        await using (var app = await StartApplicationAsync(database.DatabasePath, environment))
        {
            using var client = CreateClient(app);
            using var liveness = await client.GetAsync("/health/live");
            using var readiness = await client.GetAsync("/health/ready");
            using var legacyHealth = await client.GetAsync("/health");
            Assert.That(liveness.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(readiness.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(legacyHealth.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var health = await readiness.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(health.GetProperty("checks").GetProperty("trading-database").GetProperty("status").GetString(), Is.EqualTo("Healthy"));

            using var unauthorized = await client.GetAsync("/api/budget");
            Assert.That(unauthorized.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(unauthorized.Headers.WwwAuthenticate.Single().Scheme, Is.EqualTo("ApiKey"));
            client.DefaultRequestHeaders.Add("X-Admin-Token", "wrong-token");
            using var wrongToken = await client.GetAsync("/api/documents");
            Assert.That(wrongToken.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            client.DefaultRequestHeaders.Remove("X-Admin-Token");
            client.DefaultRequestHeaders.Add("X-Admin-Token", AdminToken);
            foreach (var path in new[] { "/api/version", "/api/config/limits", "/api/telemetry/research", "/api/budget", "/api/signals", "/api/documents" })
            {
                using var response = await client.GetAsync(path);
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
                Assert.That(response.Content.Headers.ContentType!.MediaType, Is.EqualTo("application/json"), path);
            }

            var historicalEvent = new HistoricalEvent("restart-event", "policy", "US", EventDate, EventDate,
                0.5, null, "https://example.org/policy", "Policy decision");
            using var savedEvent = await client.PostAsJsonAsync("/api/historical/events", historicalEvent);
            using var savedContext = await client.PostAsJsonAsync("/api/historical/contexts",
                new HistoricalContext(historicalEvent.Id, 2, 1, 10, 0.4, "normal"));
            using var savedBars = await client.PostAsJsonAsync("/api/historical/bars",
                new[] { new HistoricalBar("SPX", EventDate, 100), new HistoricalBar("SPX", EventDate.AddDays(1), 110) });
            Assert.That(savedEvent.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(savedContext.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(savedBars.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var returns = Enumerable.Range(0, 40).Select(index => (index - 20) * 0.001).ToArray();
            using var riskResponse = await client.PostAsJsonAsync("/api/quant/risk", new RiskRequest(returns));
            riskResponse.EnsureSuccessStatusCode();
            var risk = await riskResponse.Content.ReadFromJsonAsync<RiskReport>();
            Assert.That(risk!.Observations, Is.EqualTo(40));
            Assert.That(risk.HistoricalCVaR, Is.GreaterThanOrEqualTo(risk.HistoricalVaR));
            var assetReturns = returns.Select(value => 0.001 + 2 * value).ToArray();
            using var factorResponse = await client.PostAsJsonAsync("/api/quant/factors", new FactorRequest(assetReturns, [returns]));
            factorResponse.EnsureSuccessStatusCode();
            var factors = await factorResponse.Content.ReadFromJsonAsync<FactorRegressionResult>();
            Assert.That(factors!.Betas[0], Is.EqualTo(2).Within(0.001));
            using var capmResponse = await client.PostAsJsonAsync("/api/quant/capm", new CapmRequest(assetReturns, returns, 0));
            capmResponse.EnsureSuccessStatusCode();
            var capm = await capmResponse.Content.ReadFromJsonAsync<CapmResult>();
            Assert.That(capm!.Beta, Is.EqualTo(2).Within(0.001));
            using var scenarioResponse = await client.PostAsJsonAsync("/api/quant/scenarios",
                new ScenarioRequest([0.5, 0.5], [[0.1], [-0.1]], [1.0]));
            scenarioResponse.EnsureSuccessStatusCode();
            var scenarios = await scenarioResponse.Content.ReadFromJsonAsync<ScenarioResult>();
            Assert.That(scenarios!.ExpectedReturn, Is.Zero.Within(1e-12));
            Assert.That(scenarios.LossProbability, Is.EqualTo(0.5));
            using var garchResponse = await client.PostAsJsonAsync("/api/quant/garch", new GarchRequest(returns, 0.00001, 0.1, 0.8));
            garchResponse.EnsureSuccessStatusCode();
            var garch = await garchResponse.Content.ReadFromJsonAsync<GarchForecast>();
            Assert.That(garch!.NextVariance, Is.GreaterThan(0));
            using var foldsResponse = await client.PostAsJsonAsync("/api/quant/walk-forward", new WalkForwardRequest(100, 30, 10, 2));
            Assert.That(foldsResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var studyResponse = await client.PostAsJsonAsync("/api/quant/event-study", new EventStudyRequest([0.03, 0.04], [0.01, 0.02]));
            studyResponse.EnsureSuccessStatusCode();
            var study = await studyResponse.Content.ReadFromJsonAsync<EventStudyResult>();
            Assert.That(study!.CumulativeAbnormalReturn, Is.EqualTo(0.04).Within(1e-12));
            using var invalidCovariance = await client.PostAsJsonAsync("/api/quant/markowitz", new MarkowitzRequest([0.01, 0.02], [[0.01]]));
            Assert.That(invalidCovariance.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var portfolioResponse = await client.PostAsJsonAsync("/api/quant/markowitz",
                new MarkowitzRequest([0.01, 0.02], [[0.01, 0.0], [0.0, 0.02]]));
            Assert.That(portfolioResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var optionResponse = await client.PostAsJsonAsync("/api/quant/black-scholes", new OptionRequest(true, 100, 100, 1, 0.03, 0.2));
            optionResponse.EnsureSuccessStatusCode();
            var option = await optionResponse.Content.ReadFromJsonAsync<JsonElement>();
            using var impliedResponse = await client.PostAsJsonAsync("/api/quant/implied-volatility",
                new ImpliedVolRequest(true, option.GetProperty("price").GetDouble(), 100, 100, 1, 0.03));
            impliedResponse.EnsureSuccessStatusCode();
            var implied = await impliedResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(implied.GetProperty("volatility").GetDouble(), Is.EqualTo(0.2).Within(1e-5));

            using var invalidRisk = await client.PostAsJsonAsync("/api/quant/risk", new RiskRequest([]));
            Assert.That(invalidRisk.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            var problem = await invalidRisk.Content.ReadFromJsonAsync<JsonElement>();
            Assert.That(problem.GetProperty("title").GetString(), Is.EqualTo("Unexpected server error"));
            Assert.That(problem.GetProperty("traceId").GetString(), Is.Not.Empty);
            Assert.That(await invalidRisk.Content.ReadAsStringAsync(), Does.Not.Contain("StackTrace"));

            if (environment == "Development")
            {
                using var swagger = await client.GetAsync("/swagger/v1/swagger.json");
                Assert.That(swagger.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }
            await app.StopAsync();
        }

        await using (var restarted = await StartApplicationAsync(database.DatabasePath, environment))
        {
            using var client = CreateClient(restarted);
            client.DefaultRequestHeaders.Add("X-Admin-Token", AdminToken);
            var events = await client.GetFromJsonAsync<HistoricalEvent[]>("/api/historical/events");

            Assert.That(events, Has.Length.EqualTo(1));
            Assert.That(events![0].Id, Is.EqualTo("restart-event"));
            Assert.That(events[0].FirstKnownAt, Is.EqualTo(EventDate));
            await restarted.StopAsync();
        }
    }

    private static async Task<WebApplication> StartApplicationAsync(string databasePath, string environment)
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
        await InvokeAsync("HostServiceRegistration", "RegisterAsync", builder);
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
        return new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()), Timeout = TimeSpan.FromSeconds(10) };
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
