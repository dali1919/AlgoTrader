using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record ArchiveCoverage(int Available, int Selected, string[] EmptyMonths, bool Truncated, int MetadataExcluded);
