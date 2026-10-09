using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record DiscoverySettings(int MaxAssets = 500, int Lookback = 90, int MinHistory = 40, double ShockThreshold = 4, int PrecursorDays = 30, int ForecastDays = 10, int EmbargoDays = 10, int MinimumExposure = 10);
