using System.Collections.Concurrent;
using System.Net;
using AlgoTrader.Host;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.IntegrationTests;

public sealed class OperationalErrorBoundaryTests
{
    [TestCase("argument", HttpStatusCode.BadRequest)]
    [TestCase("unexpected", HttpStatusCode.InternalServerError)]
    [TestCase("limit", HttpStatusCode.RequestEntityTooLarge)]
    [TestCase("busy", HttpStatusCode.Conflict)]
    public async Task Request_ExceptionContainsCredentials_PreservesStatusWithoutLeakingPayload(string failure, HttpStatusCode expected)
    {
        // Arrange
        const string secret = "lot4-synthetic-secret-do-not-export";
        var logs = new ConcurrentQueue<string>();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new RecordingLoggerProvider(logs));
        builder.Services.AddControllers();
        builder.Services.AddHealthChecks();
        builder.Configuration["ALGOTRADER_ADMIN_TOKEN"] = "lot4-admin";
        await using var app = builder.Build();
        HostApplicationPipeline.Configure(app);
        Exception exception = failure switch
        {
            "unexpected" => new InvalidOperationException("Authorization: Bearer " + secret),
            "limit" => new AlgoTrader.Domain.ContentReadLimitExceededException(secret),
            "busy" => new AlgoTrader.Application.OperationInProgressException(secret),
            _ => new ArgumentException("https://provider.example/?apikey=" + secret)
        };
        app.MapGet("/api/lot4/failure", () => Task.FromException<IResult>(exception));
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.Single()
            ?? throw new AssertionException("Missing listening address.");
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("X-Admin-Token", "lot4-admin");

        // Act
        using var response = await client.GetAsync("/api/lot4/failure");
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(expected));
        Assert.That(body, Does.Not.Contain(secret));
        Assert.That(body, Does.Contain("traceId"));
        Assert.That(string.Join("\n", logs), Does.Not.Contain(secret));
        Assert.That(string.Join("\n", logs), Does.Contain(exception.GetType().Name));
        if (failure == "limit")
        {
            Assert.That(body, Does.Contain("Narrow the date range or requested scope"));
        }
        await app.StopAsync();
    }

    private sealed class RecordingLoggerProvider(ConcurrentQueue<string> logs) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(logs);
        public void Dispose() { }
    }

    private sealed class RecordingLogger(ConcurrentQueue<string> logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => logs.Enqueue(formatter(state, exception) + exception);
    }
}

