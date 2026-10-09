using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AlgoTrader.Prediction;

public sealed record EvidenceCluster(string Id, string[] DocumentIds, string[] Publishers, string RepresentativeText, DateTimeOffset FirstAvailableAt, int IndependentPublishers, bool Corroborated, bool ContainsUnverifiedClaim);
