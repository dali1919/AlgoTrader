using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

public enum PositionPhase
{
    Invested,
    Defensive,
    Reentry
}
