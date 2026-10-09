using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

public sealed record PositionState(string Symbol, PositionPhase Phase, double TargetExposure, DateTimeOffset UpdatedAt);
