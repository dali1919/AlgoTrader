using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace AlgoTrader.Trading;

public enum PositionPhase
{
    Invested,
    Defensive,
    Reentry
}
