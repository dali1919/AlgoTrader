using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class AdoMarketBarRepository(string connectionString, ILogger<AdoMarketBarRepository> log)
{
    // Single writer transaction and prepared parameterized command. SQLite WAL permits concurrent readers.
    public async Task<int> UpsertAsync(IReadOnlyList<MarketBarInput> bars, CancellationToken cancellationToken)
    {
        if (bars.Count > 100_000)
        {
            throw new ArgumentOutOfRangeException(nameof(bars));
        }

        foreach (var b in bars)
        {
            if (string.IsNullOrWhiteSpace(b.Symbol) || b.Symbol.Length > 32 || b.Open <= 0 || b.High < Math.Max(b.Open, b.Close) || b.Low > Math.Min(b.Open, b.Close) || b.Low <= 0 || b.Volume < 0 || !double.IsFinite(b.Close) || !double.IsFinite(b.Volume))
            {
                throw new ArgumentException("Invalid OHLCV bar");
            }
        }

        await using var c = new SqliteConnection(connectionString);
        await c.OpenAsync(cancellationToken);
        await using var tx = await c.BeginTransactionAsync(cancellationToken);
        await using var cmd = c.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = "INSERT INTO MarketBars (Symbol,TimestampUtc,Open,High,Low,Close,Volume) VALUES ($s,$t,$o,$h,$l,$c,$v) ON CONFLICT(Symbol,TimestampUtc) DO UPDATE SET Open=excluded.Open,High=excluded.High,Low=excluded.Low,Close=excluded.Close,Volume=excluded.Volume";
        var pS = cmd.Parameters.Add("$s", SqliteType.Text);
        var pT = cmd.Parameters.Add("$t", SqliteType.Text);
        var pO = cmd.Parameters.Add("$o", SqliteType.Real);
        var pH = cmd.Parameters.Add("$h", SqliteType.Real);
        var pL = cmd.Parameters.Add("$l", SqliteType.Real);
        var pC = cmd.Parameters.Add("$c", SqliteType.Real);
        var pV = cmd.Parameters.Add("$v", SqliteType.Real);
        cmd.Prepare();
        foreach (var b in bars)
        {
            pS.Value = b.Symbol.ToUpperInvariant();
            pT.Value = b.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            pO.Value = b.Open;
            pH.Value = b.High;
            pL.Value = b.Low;
            pC.Value = b.Close;
            pV.Value = b.Volume;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        log.LogInformation("Upserted {BarCount} OHLCV rows", bars.Count);
        return bars.Count;
    }

    public async Task<IReadOnlyList<MarketBarInput>> ReadAsync(string symbol, DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(symbol) || to < from)
        {
            throw new ArgumentException("Invalid query");
        }

        await using var c = new SqliteConnection(connectionString);
        await c.OpenAsync(cancellationToken);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT Symbol,TimestampUtc,Open,High,Low,Close,Volume FROM MarketBars WHERE Symbol=$s AND TimestampUtc >= $f AND TimestampUtc <= $t ORDER BY TimestampUtc LIMIT $n";
        cmd.Parameters.AddWithValue("$s", symbol.ToUpperInvariant());
        cmd.Parameters.AddWithValue("$f", from.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("$t", to.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("$n", Math.Clamp(limit, 1, 100_000));
        var result = new List<MarketBarInput>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            result.Add(new(r.GetString(0), DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6)));
        }

        return result;
    }
}
