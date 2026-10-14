using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace AlgoTrader.Trading;

public sealed record PositionState(string Symbol, PositionPhase Phase, double TargetExposure, DateTimeOffset UpdatedAt);
