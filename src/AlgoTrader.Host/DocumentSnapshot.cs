using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record DocumentSnapshot(string Id, string SourceUrl, string Text, string Publisher, DateTimeOffset PublishedAt, DateTimeOffset FirstAvailableAt, DateTimeOffset CollectedAt, string AvailabilityBasis, string[]? RelatedSymbols = null, EvidenceClaim[]? Claims = null, string Kind = "article");
