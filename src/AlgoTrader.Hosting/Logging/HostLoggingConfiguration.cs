using Serilog;
using Serilog.Events;

namespace AlgoTrader.Host;

internal static class HostLoggingConfiguration
{
    private const string DefaultLogDirectory = "logs";
    private const string LogFileNamePattern = "algotrader-.log";
    private const long MaximumFileSizeBytes = 10 * 1024 * 1024;
    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}";

#if DEBUG
    private const LogEventLevel MinimumLogLevel = LogEventLevel.Debug;
    private const int RetainedFileCountLimit = 7;
#else
    private const LogEventLevel MinimumLogLevel = LogEventLevel.Information;
    private const int RetainedFileCountLimit = 30;
#endif

    public static Serilog.ILogger CreateBootstrapLogger()
    {
        return new LoggerConfiguration()
            .MinimumLevel.Is(MinimumLogLevel)
            .WriteTo.Console(outputTemplate: OutputTemplate)
            .CreateLogger();
    }

    public static Serilog.ILogger CreateLogger(IConfiguration configuration)
    {
        var configuredLogDirectory = configuration["Logging:LogDirectory"];
        var logDirectory = string.IsNullOrWhiteSpace(configuredLogDirectory)
            ? DefaultLogDirectory
            : configuredLogDirectory;

        Directory.CreateDirectory(logDirectory);
        var logFilePath = Path.Combine(logDirectory, LogFileNamePattern);

        var logger = new LoggerConfiguration()
            .MinimumLevel.Is(MinimumLogLevel)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate: OutputTemplate)
            .WriteTo.File(
                logFilePath,
                outputTemplate: OutputTemplate,
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: MaximumFileSizeBytes,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: RetainedFileCountLimit)
            .CreateLogger();

#if DEBUG
        logger.Debug("Debug build logging profile is active.");
#endif

        return logger;
    }
}
