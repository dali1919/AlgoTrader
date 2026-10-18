using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteMarketObservationReader(string connectionString) : IMarketObservationReader
{
    public async Task<NativeMarketObservation[]> ReadObservationsAsync(string symbol, DateTimeOffset fromUtc, DateTimeOffset asOfUtc,
        string temporalMode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(symbol) || fromUtc > asOfUtc || temporalMode is not ("StrictObservedAsOf" or "HistoricalReconstruction"))
        {
            throw new ArgumentException("Invalid market scope or temporal mode.");
        }
        await new MarketRevisionJournal(connectionString).InitializeAsync(cancellationToken);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT id,payload_json,data_hash,captured_ticks FROM market_bar_revisions r WHERE symbol=$symbol AND bar_ticks BETWEEN $from AND $at AND ($strict=0 OR captured_ticks<=$at) AND NOT EXISTS (SELECT 1 FROM market_bar_quarantine q WHERE q.symbol=r.symbol AND q.bar_ticks=r.bar_ticks AND ($strict=0 OR q.observed_ticks<=$at)) ORDER BY sequence LIMIT 100001";
        command.Parameters.AddWithValue("$symbol", symbol.ToUpperInvariant());
        command.Parameters.AddWithValue("$from", fromUtc.UtcTicks);
        command.Parameters.AddWithValue("$at", asOfUtc.UtcTicks);
        command.Parameters.AddWithValue("$strict", temporalMode == "StrictObservedAsOf" ? 1 : 0);
        var rows = new List<NativeMarketObservation>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(Decode(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3)));
        }
        if (rows.Count > 100000)
        {
            throw new ContentReadLimitExceededException("Market source window exceeds the bounded profile.");
        }
        return rows.ToArray();
    }

    internal static NativeMarketObservation Decode(string id, string json, string hash, long ticks)
    {
        var bar = JsonSerializer.Deserialize<MarketBarInput>(json) ?? throw new InvalidDataException("Market source is absent.");
        if (MarketRevisionJournal.Fingerprint(bar) != hash)
        {
            throw new InvalidDataException("Market source checksum mismatch.");
        }
        return new(id, bar.Symbol, bar.Provider, bar.TimestampUtc, new(ticks, TimeSpan.Zero), bar.Open, bar.High, bar.Low,
            bar.Close, bar.Volume, bar.SourceInstrumentId, bar.CatalogVersionId, bar.BarSize, bar.Adjustment, hash, bar.SourceProviderSymbol,
            bar.AdjustedClose, bar.AdjustedCloseBasis, bar.AdjustmentVintage, bar.CloseConvention);
    }
}
