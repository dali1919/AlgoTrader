using System;
using System.Threading.Tasks;

namespace AlgoTrader.Host;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            var builder = WebApplication.CreateBuilder(args);
            await HostServiceRegistration.RegisterAsync(builder);

            var app = builder.Build();
            await HostApplicationInitializer.InitializeAsync(app);
            HostApplicationPipeline.Configure(app);

            await app.RunAsync();
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("ERROR: " + exception.Message);
            return 1;
        }
    }
}
