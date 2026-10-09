using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record EvidenceClaim(string Topic, string Direction, string Evidence, string Status = "reported");
