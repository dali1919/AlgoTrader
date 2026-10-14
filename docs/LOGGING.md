# Logging

AlgoTrader.Hosting supplies console/rolling-file logging to all four business APIs and the compatibility Host. Configure a distinct Logging__LogDirectory per process/application; shared composition does not supply centralized tracing or a global telemetry store.

## Build profiles

- Debug builds include application events from Debug and higher.
- Release builds include application events from Information and higher.
- Microsoft framework and EF Core database-command categories are limited to Warning. Host lifecycle information remains visible.

.NET `ILogger` levels map to the file levels: Trace to Verbose, Debug to Debug, Information to Information, Warning to Warning, Error to Error, and Critical to Fatal. Log exceptions with the exception overload so the stack trace is retained.

## File limits

The default directory is `logs`, configurable with `Logging:LogDirectory` or the `Logging__LogDirectory` environment variable. File names include the date and an optional sequence suffix.

Files roll daily and at 10 MiB. Debug keeps at most 7 rolled files; Release keeps at most 30. This caps retained files at approximately 70 MiB in Debug and 300 MiB in Release, including the current file. Older files are removed by the rolling file sink. Keep per-item messages at Debug and log progress at batch or summary level to limit write volume in long-running loops.

Never include API keys, authorization headers, or other secrets in log messages.
