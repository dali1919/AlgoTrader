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

public sealed class DataHubOptions
{
    public bool Enabled { get; set; } = false;
    public int IntervalMinutes { get; set; } = 1440;
    public int MaxAssets { get; set; } = 20;
    public string[] StooqSymbols { get; set; } = new[] { "^spx", "^ndq", "^dji", "^dax", "^ftse", "aapl.us", "msft.us", "nvda.us", "amzn.us", "googl.us", "meta.us", "tsla.us", "brk-b.us", "jpm.us", "v.us", "wmt.us", "xom.us", "jnj.us", "asml.nl", "sap.de" };
    public string[] FredSeries { get; set; } = new[] { "FEDFUNDS", "CPIAUCSL", "UNRATE" };
    public string[] NewsQueries { get; set; } = new[] { "central bank", "geopolitical conflict" };
    public int MaxNewsPerQuery { get; set; } = 25;
}
