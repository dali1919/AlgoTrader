using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed record EvidenceObservation(string DocumentId, string Url, string Quote, string Topic, string Direction, DateTimeOffset FirstSeenAt, bool PrimarySource, string ContentHash);
