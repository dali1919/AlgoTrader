using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed record FilterDecision(bool Accepted, string Reason, SourceDocument? Prepared);
