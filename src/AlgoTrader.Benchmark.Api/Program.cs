using AlgoTrader.Benchmark.Api;
using AlgoTrader.MarketData;
using Microsoft.OpenApi.Models;

namespace AlgoTrader.Benchmark.Api;

internal static class Program
{
    private static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        ConfigureServices(builder);

        var app = builder.Build();
        ConfigurePipeline(app);
        app.Run();
    }

    private static void ConfigureServices(WebApplicationBuilder builder)
    {
        builder.Configuration.AddJsonFile(
            "appsettings.Local.json",
            optional: true,
            reloadOnChange: true);
        builder.Configuration.AddEnvironmentVariables();
        builder.Services.AddControllers();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
            options.SwaggerDoc(
                "v1",
                new OpenApiInfo
                {
                    Title = "Benchmark Test",
                    Version = "v1",
                    Description = "Read-only direct provider checks for configured daily market history and intraday data."
                }));

        builder.Services.AddHttpClient("market-data", client =>
        {
            client.Timeout = TimeSpan.FromMinutes(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "AlgoTrader-Benchmark/1.0 (research)");
        });

        RegisterProviders(builder);
        RegisterAssets(builder);
    }

    private static void RegisterProviders(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<IMarketHistoryProvider>(services =>
            new TwelveDataMarketHistoryProvider(
                services.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("market-data"),
                builder.Configuration["TWELVEDATA_API_KEY"] ?? string.Empty));

        builder.Services.AddSingleton<IMarketHistoryProvider>(services =>
            new AlpacaMarketHistoryProvider(
                services.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("market-data"),
                builder.Configuration["ALPACA_API_KEY_ID"] ?? string.Empty,
                builder.Configuration["ALPACA_API_SECRET_KEY"] ?? string.Empty));

        builder.Services.AddSingleton<IIntradayMarketDataProvider>(services =>
            new AlphaVantageIntradayProvider(
                services.GetRequiredService<IHttpClientFactory>()
                    .CreateClient("market-data"),
                builder.Configuration["ALPHAVANTAGE_API_KEY"] ?? string.Empty));
    }

    private static void RegisterAssets(WebApplicationBuilder builder)
    {
        var configuredAssets = builder.Configuration
            .GetSection("DataHub:Assets")
            .Get<MarketDataAssetConfiguration[]>() ?? [];

        if (configuredAssets.Length is < 1 or > 20)
        {
            throw new InvalidOperationException(
                "Configure between 1 and 20 assets under DataHub:Assets.");
        }

        builder.Services.AddSingleton(new BenchmarkAssetCatalog(configuredAssets));
    }

    private static void ConfigurePipeline(WebApplication app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Benchmark Test v1");
            options.RoutePrefix = "swagger";
        });

        app.MapControllers();
        app.MapGet("/", () => Results.Redirect("/swagger"));
    }
}
