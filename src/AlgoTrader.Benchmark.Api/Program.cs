using AlgoTrader.Benchmark.Api;
using AlgoTrader.MarketData;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddEnvironmentVariables();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
    options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
    {
        Title = "Benchmark Test",
        Version = "v1",
        Description = "Read-only direct provider checks for configured daily market history and intraday data."
    }));
builder.Services.AddHttpClient("market-data", client =>
{
    client.Timeout = TimeSpan.FromMinutes(3);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("AlgoTrader-Benchmark/1.0 (research)");
});
builder.Services.AddSingleton<IMarketHistoryProvider>(services =>
    new TwelveDataMarketHistoryProvider(
        services.GetRequiredService<IHttpClientFactory>().CreateClient("market-data"),
        builder.Configuration["TWELVEDATA_API_KEY"] ?? string.Empty));
builder.Services.AddSingleton<IMarketHistoryProvider>(services =>
    new AlpacaMarketHistoryProvider(
        services.GetRequiredService<IHttpClientFactory>().CreateClient("market-data"),
        builder.Configuration["ALPACA_API_KEY_ID"] ?? string.Empty,
        builder.Configuration["ALPACA_API_SECRET_KEY"] ?? string.Empty));
builder.Services.AddSingleton<IIntradayMarketDataProvider>(services =>
    new AlphaVantageIntradayProvider(
        services.GetRequiredService<IHttpClientFactory>().CreateClient("market-data"),
        builder.Configuration["ALPHAVANTAGE_API_KEY"] ?? string.Empty));

var configuredAssets = builder.Configuration
    .GetSection("DataHub:Assets")
    .Get<MarketDataAssetConfiguration[]>() ?? [];
if (configuredAssets.Length is < 1 or > 20)
{
    throw new InvalidOperationException("Configure between 1 and 20 assets under DataHub:Assets.");
}

builder.Services.AddSingleton(new BenchmarkAssetCatalog(configuredAssets));

var app = builder.Build();
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Benchmark Test v1");
    options.RoutePrefix = "swagger";
});
app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger"));
app.Run();
