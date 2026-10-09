using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record MacroVintage(string Series, DateOnly ObservationDate, double Value, DateTimeOffset AvailableAt, string Source);
