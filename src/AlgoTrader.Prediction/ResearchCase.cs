using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record ResearchCase(string ShockId, string Symbol, DateTimeOffset At, double Return, string[] PriorDocumentIds, string[] PriorFeatures);
