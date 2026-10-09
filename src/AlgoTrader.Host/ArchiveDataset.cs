using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record ArchiveDataset(ResearchDocument[] Documents, ArchiveCoverage Coverage);
