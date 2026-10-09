using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

// Discovery is label-free: no event names or crisis dates are embedded in this engine.
public sealed record MarketObservation(string Symbol, DateTimeOffset At, double AdjustedClose);
