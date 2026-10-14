using AlgoTrader.Host;
using Serilog;

namespace AlgoTrader.Hosting;

public static class BusinessApplicationRunner
{
    public static async Task<int> RunAsync(string[] args, BusinessApplication application)
    {
        Log.Logger = HostLoggingConfiguration.CreateBootstrapLogger();

        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = args,
                ContentRootPath = AppContext.BaseDirectory
            });
            ConfigureUrls(builder, args, Environment.GetEnvironmentVariable("ASPNETCORE_URLS"));
            builder.Services.AddSingleton(new BusinessApplicationSelection(application));
            var logger = HostLoggingConfiguration.CreateLogger(builder.Configuration);
            Log.Logger = logger;
            builder.Logging.ClearProviders();
            builder.Host.UseSerilog(logger, dispose: false);

            await HostServiceRegistration.RegisterAsync(builder);
            var app = builder.Build();
            await HostApplicationInitializer.InitializeAsync(app);
            HostApplicationPipeline.Configure(app);
            await app.RunAsync();
            return 0;
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "AlgoTrader {Application} application terminated unexpectedly.", application);
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }

    internal static void ConfigureUrls(WebApplicationBuilder builder, string[] args, string? environmentUrls)
    {
        if (!string.IsNullOrWhiteSpace(environmentUrls))
        {
            builder.WebHost.UseUrls(environmentUrls);
        }
        builder.Configuration.AddCommandLine(args);
    }
}
