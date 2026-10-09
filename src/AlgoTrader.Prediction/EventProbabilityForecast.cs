using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed record EventProbabilityForecast(string ModelId, string Category, DateTimeOffset AsOf, double Probability, double? ExpectedAbnormalReturnIfEvent, double? ScenarioExpectedAbnormalReturn, double? ImpactStdDev, string Status, string[] Warnings);
