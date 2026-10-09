using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

public sealed record SavedStrategyConfiguration(string Id, StrategyEngineSettings Settings, DateTimeOffset UpdatedAt);
