using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

// All features MUST be known by AsOf; labels are only available after OutcomeKnownAt.
public sealed record EventFeatureRow(string EventId, DateTimeOffset AsOf, DateTimeOffset OutcomeKnownAt, string EventCategory, double[] Features, bool EventOccurred, double? ForwardAbnormalReturn, string? EvidenceUrl = null);
