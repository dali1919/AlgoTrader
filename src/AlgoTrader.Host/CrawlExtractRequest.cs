using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record CrawlExtractRequest(int MaxCaptures = 20, int MaxTextCharacters = 40000);
