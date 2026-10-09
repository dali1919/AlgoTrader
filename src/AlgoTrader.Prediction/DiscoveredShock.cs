using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record DiscoveredShock(string Id, string Symbol, DateTimeOffset At, double Return, double RobustZ, string Direction);
