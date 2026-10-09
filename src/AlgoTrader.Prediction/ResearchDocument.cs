using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

// This pipeline does not know names or dates of crises. All timestamps are UTC instants.
public sealed record ResearchDocument(string Id, string Url, DateTimeOffset PublishedAt, DateTimeOffset FirstSeenAt, string Text, string Publisher, bool Verified = false, string[]? RelatedSymbols = null, string Kind = "article", EvidenceClaim[]? Claims = null);
