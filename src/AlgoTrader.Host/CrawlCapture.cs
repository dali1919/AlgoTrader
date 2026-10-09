using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record CrawlCapture(string Url, DateTimeOffset CapturedAt, string Crawl, string Digest, string WarcFile, long Offset, long Length);
