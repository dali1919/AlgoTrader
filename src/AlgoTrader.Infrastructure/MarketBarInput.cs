using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed record MarketBarInput(string Symbol, DateTimeOffset TimestampUtc, double Open, double High, double Low, double Close, double Volume);
