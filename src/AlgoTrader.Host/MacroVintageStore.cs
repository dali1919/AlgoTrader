using Microsoft.Data.Sqlite;
namespace AlgoTrader.HostV6;
public sealed record MacroVintage(string Series,DateOnly ObservationDate,double Value,DateTimeOffset AvailableAt,string Source);
public sealed class MacroVintageStore(string connection)
{
    // Current FRED snapshots become available on collection, never on the observation date.
    public async Task<MacroVintage[]> ReadAsync(string series,DateTimeOffset asOf,CancellationToken ct)
    {
        await using var db=new SqliteConnection(connection);await db.OpenAsync(ct);
        await using var cmd=db.CreateCommand();cmd.CommandText="""
          WITH eligible AS (SELECT *,ROW_NUMBER() OVER(PARTITION BY series,observation_date ORDER BY julianday(available_at) DESC) AS rank
            FROM macro_vintages WHERE series=$series AND julianday(available_at)<=julianday($asof))
          SELECT series,observation_date,value,available_at,source FROM eligible WHERE rank=1 ORDER BY observation_date
          """;
        cmd.Parameters.AddWithValue("$series",series);cmd.Parameters.AddWithValue("$asof",asOf.ToUniversalTime().ToString("O"));
        var rows=new List<MacroVintage>();await using var reader=await cmd.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))rows.Add(new(reader.GetString(0),DateOnly.ParseExact(reader.GetString(1),"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),reader.GetDouble(2),DateTimeOffset.Parse(reader.GetString(3),System.Globalization.CultureInfo.InvariantCulture),reader.GetString(4)));
        return rows.ToArray();
    }
}
public sealed record ResearchPortfolioRequest(AlgoTrader.Prediction.MarketObservation[] Market,AlgoTrader.Prediction.WalkForwardPoint[] Forecasts,
    string BaseCurrency,bool TradablePricesConfirmed,AlgoTrader.Prediction.PortfolioSettings? Settings=null);
