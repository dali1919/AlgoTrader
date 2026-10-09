using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed record EvidenceAssessment(string Topic, int IndependentSources, bool HasPrimarySource, bool Verified, string[] EvidenceIds, string[] Warnings);
