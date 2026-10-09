using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class OrderEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ClientOrderId { get; set; } = "";
    public string Symbol { get; set; } = "";
    public decimal Quantity
    {
        get; set;
    }
    public decimal? LimitPrice
    {
        get; set;
    }
    public string Side { get; set; } = "";
    public string Status { get; set; } = "Pending";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
