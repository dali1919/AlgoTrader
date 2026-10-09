using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record ResearchSignal(string DocumentId, string Feature, double Strength, DateTimeOffset AvailableAt, string Url, bool Verified, string? ClusterId = null, string[]? RelatedSymbols = null, string Status = "reported");
