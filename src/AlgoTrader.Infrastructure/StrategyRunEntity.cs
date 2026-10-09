using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class StrategyRunEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string StrategyId { get; set; } = "";
    public DateTime StartedUtc
    {
        get; set;
    }
    public DateTime? FinishedUtc
    {
        get; set;
    }
    public string Status { get; set; } = "Running";
    public string? Error
    {
        get; set;
    }
}
