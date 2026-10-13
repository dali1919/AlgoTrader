using System;
using System.Threading.Tasks;
using Serilog;

namespace AlgoTrader.Host;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Log.Logger = HostLoggingConfiguration.CreateBootstrapLogger();

        try
        {
            var builder = WebApplication.CreateBuilder(args);
            var applicationLogger = HostLoggingConfiguration.CreateLogger(builder.Configuration);
            Log.Logger = applicationLogger;

            builder.Logging.ClearProviders();
            builder.Host.UseSerilog(applicationLogger, dispose: false);

            await HostServiceRegistration.RegisterAsync(builder);

            var app = builder.Build();
            await HostApplicationInitializer.InitializeAsync(app);
            HostApplicationPipeline.Configure(app);

            await app.RunAsync();
            return 0;
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "AlgoTrader host terminated unexpectedly.");
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }
}
