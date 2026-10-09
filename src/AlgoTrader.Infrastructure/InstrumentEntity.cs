using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class InstrumentEntity
{
    public string Symbol { get; set; } = "";
    public string Currency { get; set; } = "USD";
    public string Exchange { get; set; } = "";
}
