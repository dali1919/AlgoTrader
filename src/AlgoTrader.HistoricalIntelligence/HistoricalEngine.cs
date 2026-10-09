using Microsoft.Data.Sqlite;
using AlgoTrader.Quant;
using System.Globalization;
using System.Text.Json;

namespace AlgoTrader.HistoricalIntelligence;

public sealed record HistoricalEvent(string Id,string Category,string Region,DateTimeOffset OccurredAt,DateTimeOffset FirstKnownAt,double Severity,double? Surprise,string SourceUrl,string Description);
public sealed record HistoricalBar(string Symbol,DateTimeOffset Timestamp,double Close);
public sealed record HistoricalContext(string EventId,double? Inflation,double? PolicyRate,double? Volatility,double? ExpectedProbability,string? Regime);
public sealed record EventImpact(string EventId,string Symbol,int HorizonBars,double ActualReturn,double BenchmarkReturn,double AbnormalReturn,DateTimeOffset From,DateTimeOffset To);
public sealed record AnalogMatch(string EventId,double Distance,double Weight,HistoricalEvent Event);
public sealed record ImpactForecast(string Symbol,int HorizonBars,double ConditionalMean,double ConditionalStdDev,double P05,double P50,double P95,int SampleSize,IReadOnlyList<AnalogMatch> Analogs);

public static class HistoricalAnalytics
{
    // Uses last known bar strictly before information arrival; after-bar offsets are trading bars, not calendar days.
    public static IReadOnlyList<EventImpact> CalculateImpacts(HistoricalEvent ev,IReadOnlyList<HistoricalBar> asset,IReadOnlyList<HistoricalBar> benchmark,int[] horizons,double alpha=0,double beta=1)
    {
        if(horizons.Length==0||horizons.Any(h=>h<=0)||!double.IsFinite(alpha)||!double.IsFinite(beta))throw new ArgumentException("Invalid horizons or factor coefficients");
        static HistoricalBar[] Validate(IReadOnlyList<HistoricalBar> bars){var ordered=bars.OrderBy(b=>b.Timestamp).ToArray();if(ordered.Any(b=>b.Close<=0||!double.IsFinite(b.Close))||ordered.Zip(ordered.Skip(1)).Any(p=>p.First.Timestamp==p.Second.Timestamp))throw new ArgumentException("Prices must be finite, positive and unique by timestamp");return ordered;}
        var a=Validate(asset);var b=Validate(benchmark);
        // Exact timestamp matching prevents silent use of mismatched trading calendars.
        var joined=(from x in a join y in b on x.Timestamp equals y.Timestamp orderby x.Timestamp select (Time:x.Timestamp,Asset:x.Close,Benchmark:y.Close)).ToArray();
        var start=Array.FindLastIndex(joined,x=>x.Time<ev.FirstKnownAt);
        if(start<0)return Array.Empty<EventImpact>();
        var result=new List<EventImpact>();
        foreach(var h in horizons.Distinct().Order()){
            if(start+h>=joined.Length)continue;
            var end=joined[start+h];var begin=joined[start];
            double ar=end.Asset/begin.Asset-1,br=end.Benchmark/begin.Benchmark-1;
            result.Add(new EventImpact(ev.Id,a.FirstOrDefault()?.Symbol??"",h,ar,br,ar-(alpha+beta*br),begin.Time,end.Time));
        }
        return result;
    }

    public static IReadOnlyList<AnalogMatch> FindAnalogs(HistoricalContext target,IReadOnlyList<(HistoricalEvent Event,HistoricalContext Context)> candidates,DateTimeOffset asOf,int take=20)
    {
        if(take<1)throw new ArgumentOutOfRangeException(nameof(take));
        var ranked=new List<(HistoricalEvent Event,double Distance)>();
        foreach(var (ev,c) in candidates){
            if(ev.FirstKnownAt>=asOf||ev.OccurredAt>=asOf||ev.Id==target.EventId)continue;
            double sum=0;int count=0;
            void Add(double? x,double? y,double scale){if(x is not null&&y is not null){sum+=Math.Pow((x.Value-y.Value)/scale,2);count++;}}
            Add(target.Inflation,c.Inflation,3);Add(target.PolicyRate,c.PolicyRate,3);Add(target.Volatility,c.Volatility,20);Add(target.ExpectedProbability,c.ExpectedProbability,.25);
            if(count==0)continue;
            double distance=Math.Sqrt(sum/count)+(target.Regime is not null&&c.Regime is not null&&target.Regime!=c.Regime?1:0);
            ranked.Add((ev,distance));
        }
        var nearest=ranked.OrderBy(x=>x.Distance).Take(take).ToArray();
        if(nearest.Length==0)return Array.Empty<AnalogMatch>();
        var weights=nearest.Select(x=>Math.Exp(-Math.Min(50,x.Distance))).ToArray();var total=weights.Sum();
        return nearest.Select((x,i)=>new AnalogMatch(x.Event.Id,x.Distance,weights[i]/total,x.Event)).ToArray();
    }

    public static ImpactForecast Forecast(string symbol,int horizon,IReadOnlyList<AnalogMatch> matches,IReadOnlyList<EventImpact> impacts)
    {
        var impactMap=impacts.Where(x=>x.Symbol.Equals(symbol,StringComparison.OrdinalIgnoreCase)&&x.HorizonBars==horizon).GroupBy(x=>x.EventId).ToDictionary(g=>g.Key,g=>g.First().AbnormalReturn);
        var selected=matches.Where(m=>impactMap.ContainsKey(m.EventId)).ToArray();
        if(selected.Length<3)throw new InvalidOperationException("At least three historical analogs with observed impacts required");
        double weightSum=selected.Sum(x=>x.Weight);if(weightSum<=0)throw new InvalidOperationException("Invalid weights");
        var points=selected.Select(x=>(Value:impactMap[x.EventId],Weight:x.Weight/weightSum)).OrderBy(x=>x.Value).ToArray();
        double mean=points.Sum(x=>x.Value*x.Weight),variance=points.Sum(x=>x.Weight*Math.Pow(x.Value-mean,2));
        double Quantile(double p){double cumulative=0;foreach(var point in points){cumulative+=point.Weight;if(cumulative>=p)return point.Value;}return points[^1].Value;}
        return new ImpactForecast(symbol,horizon,mean,Math.Sqrt(variance),Quantile(.05),Quantile(.5),Quantile(.95),points.Length,selected);
    }
}

public sealed class HistoricalSqliteStore(string connectionString)
{
    public async Task InitializeAsync(CancellationToken ct=default){await using var db=new SqliteConnection(connectionString);await db.OpenAsync(ct);var cmd=db.CreateCommand();cmd.CommandText="""
CREATE TABLE IF NOT EXISTS historical_events(id TEXT PRIMARY KEY,category TEXT NOT NULL,region TEXT NOT NULL,occurred_at TEXT NOT NULL,first_known_at TEXT NOT NULL,severity REAL NOT NULL,surprise REAL,source_url TEXT NOT NULL,description TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS historical_bars(symbol TEXT NOT NULL,ts TEXT NOT NULL,close REAL NOT NULL CHECK(close>0),PRIMARY KEY(symbol,ts));
CREATE TABLE IF NOT EXISTS historical_contexts(event_id TEXT PRIMARY KEY,inflation REAL,policy_rate REAL,volatility REAL,expected_probability REAL,regime TEXT,FOREIGN KEY(event_id) REFERENCES historical_events(id));
CREATE INDEX IF NOT EXISTS idx_events_known ON historical_events(first_known_at);
""";await cmd.ExecuteNonQueryAsync(ct);}
    public async Task UpsertEventAsync(HistoricalEvent e,CancellationToken ct=default){await using var db=new SqliteConnection(connectionString);await db.OpenAsync(ct);var cmd=db.CreateCommand();cmd.CommandText="INSERT INTO historical_events VALUES($id,$cat,$region,$occurred,$known,$severity,$surprise,$url,$desc) ON CONFLICT(id) DO UPDATE SET category=excluded.category,region=excluded.region,occurred_at=excluded.occurred_at,first_known_at=excluded.first_known_at,severity=excluded.severity,surprise=excluded.surprise,source_url=excluded.source_url,description=excluded.description";cmd.Parameters.AddWithValue("$id",e.Id);cmd.Parameters.AddWithValue("$cat",e.Category);cmd.Parameters.AddWithValue("$region",e.Region);cmd.Parameters.AddWithValue("$occurred",e.OccurredAt.ToString("O"));cmd.Parameters.AddWithValue("$known",e.FirstKnownAt.ToString("O"));cmd.Parameters.AddWithValue("$severity",e.Severity);cmd.Parameters.AddWithValue("$surprise",(object?)e.Surprise??DBNull.Value);cmd.Parameters.AddWithValue("$url",e.SourceUrl);cmd.Parameters.AddWithValue("$desc",e.Description);await cmd.ExecuteNonQueryAsync(ct);}
    public async Task UpsertBarsAsync(IEnumerable<HistoricalBar> bars,CancellationToken ct=default){await using var db=new SqliteConnection(connectionString);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(ct);foreach(var bar in bars){if(bar.Close<=0||!double.IsFinite(bar.Close))throw new ArgumentException("Invalid price");var cmd=db.CreateCommand();cmd.Transaction=(SqliteTransaction)tx;cmd.CommandText="INSERT INTO historical_bars(symbol,ts,close) VALUES($s,$t,$c) ON CONFLICT(symbol,ts) DO UPDATE SET close=excluded.close";cmd.Parameters.AddWithValue("$s",bar.Symbol);cmd.Parameters.AddWithValue("$t",bar.Timestamp.ToString("O"));cmd.Parameters.AddWithValue("$c",bar.Close);await cmd.ExecuteNonQueryAsync(ct);}await tx.CommitAsync(ct);}
    public async Task UpsertContextAsync(HistoricalContext c,CancellationToken ct=default){await using var db=new SqliteConnection(connectionString);await db.OpenAsync(ct);var cmd=db.CreateCommand();cmd.CommandText="INSERT INTO historical_contexts VALUES($id,$i,$p,$v,$e,$r) ON CONFLICT(event_id) DO UPDATE SET inflation=excluded.inflation,policy_rate=excluded.policy_rate,volatility=excluded.volatility,expected_probability=excluded.expected_probability,regime=excluded.regime";cmd.Parameters.AddWithValue("$id",c.EventId);cmd.Parameters.AddWithValue("$i",(object?)c.Inflation??DBNull.Value);cmd.Parameters.AddWithValue("$p",(object?)c.PolicyRate??DBNull.Value);cmd.Parameters.AddWithValue("$v",(object?)c.Volatility??DBNull.Value);cmd.Parameters.AddWithValue("$e",(object?)c.ExpectedProbability??DBNull.Value);cmd.Parameters.AddWithValue("$r",(object?)c.Regime??DBNull.Value);await cmd.ExecuteNonQueryAsync(ct);}
    public async Task<IReadOnlyList<HistoricalEvent>> EventsAsync(DateTimeOffset asOf,CancellationToken ct=default){var list=new List<HistoricalEvent>();await using var db=new SqliteConnection(connectionString);await db.OpenAsync(ct);var cmd=db.CreateCommand();cmd.CommandText="SELECT id,category,region,occurred_at,first_known_at,severity,surprise,source_url,description FROM historical_events WHERE first_known_at<$asof ORDER BY first_known_at";cmd.Parameters.AddWithValue("$asof",asOf.ToString("O"));await using var r=await cmd.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))list.Add(new(r.GetString(0),r.GetString(1),r.GetString(2),DateTimeOffset.Parse(r.GetString(3),CultureInfo.InvariantCulture),DateTimeOffset.Parse(r.GetString(4),CultureInfo.InvariantCulture),r.GetDouble(5),r.IsDBNull(6)?null:r.GetDouble(6),r.GetString(7),r.GetString(8)));return list;}
    public async Task<IReadOnlyList<HistoricalBar>> BarsAsync(string symbol,DateTimeOffset asOf,CancellationToken ct=default){var list=new List<HistoricalBar>();await using var db=new SqliteConnection(connectionString);await db.OpenAsync(ct);var cmd=db.CreateCommand();cmd.CommandText="SELECT symbol,ts,close FROM historical_bars WHERE symbol=$s AND ts<$asof ORDER BY ts";cmd.Parameters.AddWithValue("$s",symbol);cmd.Parameters.AddWithValue("$asof",asOf.ToString("O"));await using var r=await cmd.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))list.Add(new(r.GetString(0),DateTimeOffset.Parse(r.GetString(1),CultureInfo.InvariantCulture),r.GetDouble(2)));return list;}
    public async Task<IReadOnlyList<(HistoricalEvent Event,HistoricalContext Context)>> AnalogsAsync(DateTimeOffset asOf,string category,CancellationToken ct=default){var events=(await EventsAsync(asOf,ct)).Where(e=>e.Category.Equals(category,StringComparison.OrdinalIgnoreCase)).ToArray();var result=new List<(HistoricalEvent,HistoricalContext)>();await using var db=new SqliteConnection(connectionString);await db.OpenAsync(ct);foreach(var ev in events){var cmd=db.CreateCommand();cmd.CommandText="SELECT inflation,policy_rate,volatility,expected_probability,regime FROM historical_contexts WHERE event_id=$id";cmd.Parameters.AddWithValue("$id",ev.Id);await using var r=await cmd.ExecuteReaderAsync(ct);if(await r.ReadAsync(ct))result.Add((ev,new HistoricalContext(ev.Id,r.IsDBNull(0)?null:r.GetDouble(0),r.IsDBNull(1)?null:r.GetDouble(1),r.IsDBNull(2)?null:r.GetDouble(2),r.IsDBNull(3)?null:r.GetDouble(3),r.IsDBNull(4)?null:r.GetString(4))));}return result;}
}
