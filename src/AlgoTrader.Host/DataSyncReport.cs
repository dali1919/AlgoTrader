using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record DataSyncReport(DateTimeOffset StartedAt, DateTimeOffset FinishedAt, int Bars, int MacroObservations, int NewsCandidates, string[] Errors, int FedDocuments = 0);
