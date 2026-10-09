using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record HistoricalDecision(string Id, string CaseId, string Category, DateTimeOffset AsOf, DateTimeOffset OutcomeKnownAt, bool Occurred, double? ForwardAbnormalReturn, string[] FeatureNames, double[] Features);
