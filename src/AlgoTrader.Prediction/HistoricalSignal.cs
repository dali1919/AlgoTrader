using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

// All timestamps are UTC. Signals are observable only from AvailableAt, not the event's occurrence.
public sealed record HistoricalSignal(string SignalId, string CaseId, DateTimeOffset AvailableAt, string Feature, double Value, string SourceUrl, DateTimeOffset? PublishedAt = null);
