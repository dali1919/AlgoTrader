using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class MarketBarEntity
{
    public string Symbol { get; set; } = "";
    public DateTimeOffset TimestampUtc
    {
        get; set;
    }
    public double Open
    {
        get; set;
    }
    public double High
    {
        get; set;
    }
    public double Low
    {
        get; set;
    }
    public double Close
    {
        get; set;
    }
    public double Volume
    {
        get; set;
    }
}
