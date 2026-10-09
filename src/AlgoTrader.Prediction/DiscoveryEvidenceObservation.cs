using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record DiscoveryEvidenceObservation(string Id, DateTimeOffset PublishedAt, DateTimeOffset FirstObservedAt, string SourceUrl, string Feature, double Intensity, string? Text = null);
