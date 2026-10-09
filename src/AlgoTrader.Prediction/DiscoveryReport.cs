using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record DiscoveryReport(string DataFingerprint, int Assets, int EligibleDays, DiscoveredShock[] Shocks, PrecursorAssociation[] Associations, string[] Warnings);
