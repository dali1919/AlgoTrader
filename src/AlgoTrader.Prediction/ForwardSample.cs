using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record ForwardSample(string Id, string Symbol, DateTimeOffset AsOf, DateTimeOffset OutcomeKnownAt, double[] Features, bool ShockWithinHorizon, double? ForwardLogReturn);
