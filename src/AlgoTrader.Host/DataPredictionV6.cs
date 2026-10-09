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
    public string[] StooqSymbols { get; set; } = ["^spx","^ndq","^dji","^dax","^ftse","aapl.us","msft.us","nvda.us","amzn.us","googl.us","meta.us","tsla.us","brk-b.us","jpm.us","v.us","wmt.us","xom.us","jnj.us","asml.nl","sap.de"];
    public string[] FredSeries { get; set; } = ["FEDFUNDS", "CPIAUCSL", "UNRATE"];
    public string[] NewsQueries { get; set; } = ["central bank", "geopolitical conflict"];
    public int MaxNewsPerQuery { get; set; } = 25;
}
public sealed record NewsCandidate(string Id,string Title,string Url,string Source,string PublishedUtc,string FirstSeenUtc,string Query);
public sealed record DataSyncReport(DateTimeOffset StartedAt,DateTimeOffset FinishedAt,int Bars,int MacroObservations,int NewsCandidates,string[] Errors);
public sealed record PredictionRequest(string Symbol,string BenchmarkSymbol,string EventCategory,int HorizonBars=5,int MinimumSamples=5,DateTimeOffset? AsOf=null);
public sealed record ScenarioPrediction(string Symbol,string EventCategory,int HorizonBars,int SampleSize,double MeanAbnormalReturn,double MedianAbnormalReturn,double P05,double P95,double ProbabilityNegative,double BenchmarkAdjustedMean,double[] HistoricalAbnormalReturns,string[] EventIds,string Warning);

public sealed class ExternalDataHub(HttpClient http,DataHubOptions options,HistoricalSqliteStore historical,AdoMarketBarRepository market,ILogger<ExternalDataHub> log)
{
    private readonly SemaphoreSlim _syncGate=new(1,1);
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    public async Task InitializeAsync(string connection,CancellationToken ct)
    {
        await using var db=new SqliteConnection(connection);await db.OpenAsync(ct);
        await using var cmd=db.CreateCommand();cmd.CommandText="""
        CREATE TABLE IF NOT EXISTS external_news_candidates(id TEXT PRIMARY KEY,title TEXT NOT NULL,url TEXT NOT NULL,source TEXT NOT NULL,published_utc TEXT NOT NULL,first_seen_utc TEXT NOT NULL,search_query TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS external_macro_observations(series TEXT NOT NULL,observation_date TEXT NOT NULL,value REAL NOT NULL,ingested_at_utc TEXT NOT NULL,PRIMARY KEY(series,observation_date));
        CREATE TABLE IF NOT EXISTS macro_vintages(series TEXT NOT NULL,observation_date TEXT NOT NULL,value REAL NOT NULL,available_at TEXT NOT NULL,source TEXT NOT NULL,PRIMARY KEY(series,observation_date,available_at));
        CREATE INDEX IF NOT EXISTS idx_news_seen ON external_news_candidates(first_seen_utc);
        """;await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task<DataSyncReport> SynchronizeAsync(string connection,CancellationToken ct)
    {
        if(!await _syncGate.WaitAsync(0,ct))throw new InvalidOperationException("Data synchronization already running");
        var start=DateTimeOffset.UtcNow;var errors=new List<string>();int bars=0,macro=0,news=0;
        try
        {
            if(options.MaxAssets is <1 or >500 || options.StooqSymbols.Length>options.MaxAssets || options.StooqSymbols.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=options.StooqSymbols.Length)throw new InvalidOperationException("Invalid asset universe or MaxAssets");
            foreach(var symbol in options.StooqSymbols)
            {
                try{bars+=await ImportStooqAsync(symbol,ct);}catch(Exception e)when(e is not OperationCanceledException){log.LogWarning(e,"Market ingestion failed for {Symbol}",symbol);errors.Add($"Stooq {symbol}: {e.Message}");}
            }
            foreach(var series in options.FredSeries.Take(30))
            {
                try{macro+=await ImportFredAsync(connection,series,ct);}catch(Exception e)when(e is not OperationCanceledException){log.LogWarning(e,"Macro ingestion failed for {Series}",series);errors.Add($"FRED {series}: {e.Message}");}
            }
            foreach(var query in options.NewsQueries.Take(10))
            {
                try{news+=await ImportGdeltAsync(connection,query,ct);}catch(Exception e)when(e is not OperationCanceledException){log.LogWarning(e,"News discovery failed for {Query}",query);errors.Add($"GDELT {query}: {e.Message}");}
            }
            return new(start,DateTimeOffset.UtcNow,bars,macro,news,errors.ToArray());
        }
        finally{_syncGate.Release();}
    }
    private async Task<int> ImportStooqAsync(string symbol,CancellationToken ct)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(symbol,@"^\^?[a-zA-Z0-9.\-]{1,24}$"))throw new ArgumentException("Invalid symbol");
        var url=$"https://stooq.com/q/d/l/?s={Uri.EscapeDataString(symbol)}&i=d";
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);response.EnsureSuccessStatusCode();
        var csv=await response.Content.ReadAsStringAsync(ct);
        var lines=csv.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length<2||!lines[0].StartsWith("Date,Open,High,Low,Close,Volume",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unexpected Stooq CSV format");
        var parsed=new List<MarketBarInput>();var historicalBars=new List<HistoricalBar>();
        foreach(var line in lines.Skip(1))
        {
            var cells=line.Trim().Split(',');if(cells.Length<6)continue;
            if(!DateTime.TryParseExact(cells[0],"yyyy-MM-dd",Inv,DateTimeStyles.None,out var day))continue;
            if(!double.TryParse(cells[1],NumberStyles.Float,Inv,out var o)||!double.TryParse(cells[2],NumberStyles.Float,Inv,out var h)||!double.TryParse(cells[3],NumberStyles.Float,Inv,out var l)||!double.TryParse(cells[4],NumberStyles.Float,Inv,out var c)||!double.TryParse(cells[5],NumberStyles.Float,Inv,out var v))continue;
            if(!new[]{o,h,l,c,v}.All(double.IsFinite)||c<=0||o<=0||h<Math.Max(o,c)||l>Math.Min(o,c)||l<=0||v<0)continue;
            // Daily bars are dated by trading session, NOT assumed to be available at midnight.
            var timestamp=new DateTimeOffset(day.Date.AddHours(23),TimeSpan.Zero);
            if(timestamp>DateTimeOffset.UtcNow)continue;
            parsed.Add(new(symbol.ToUpperInvariant(),timestamp,o,h,l,c,v));historicalBars.Add(new(symbol.ToUpperInvariant(),timestamp,c));
        }
        foreach(var chunk in parsed.Chunk(2000))await market.UpsertAsync(chunk,ct);
        foreach(var chunk in historicalBars.Chunk(2000))await historical.UpsertBarsAsync(chunk,ct);
        return parsed.Count;
    }
    private async Task<int> ImportFredAsync(string connection,string series,CancellationToken ct)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(series,@"^[A-Z0-9_]{2,32}$"))throw new ArgumentException("Invalid series");
        var url=$"https://fred.stlouisfed.org/graph/fredgraph.csv?id={Uri.EscapeDataString(series)}";
        using var response=await http.GetAsync(url,ct);response.EnsureSuccessStatusCode();
        var csv=await response.Content.ReadAsStringAsync(ct);var lines=csv.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        if(lines.Length==0||!lines[0].Contains(series,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unexpected FRED CSV format");
        await using var db=new SqliteConnection(connection);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(ct);
        await using var cmd=db.CreateCommand();cmd.Transaction=(SqliteTransaction)tx;
        cmd.CommandText="INSERT INTO macro_vintages(series,observation_date,value,available_at,source) VALUES($s,$d,$v,$a,'FRED-current-snapshot'); INSERT INTO external_macro_observations(series,observation_date,value,ingested_at_utc) VALUES($s,$d,$v,$a) ON CONFLICT(series,observation_date) DO UPDATE SET value=excluded.value,ingested_at_utc=excluded.ingested_at_utc";
        var s=cmd.Parameters.Add("$s",SqliteType.Text);var d=cmd.Parameters.Add("$d",SqliteType.Text);var v=cmd.Parameters.Add("$v",SqliteType.Real);var a=cmd.Parameters.Add("$a",SqliteType.Text);cmd.Prepare();int count=0;
        foreach(var line in lines.Skip(1))
        {
            var cells=line.Trim().Split(',');if(cells.Length!=2||!DateOnly.TryParseExact(cells[0],"yyyy-MM-dd",Inv,DateTimeStyles.None,out var date)||!double.TryParse(cells[1],NumberStyles.Float,Inv,out var value)||!double.IsFinite(value))continue;
            s.Value=series;d.Value=date.ToString("yyyy-MM-dd",Inv);v.Value=value;a.Value=DateTimeOffset.UtcNow.ToString("O");await cmd.ExecuteNonQueryAsync(ct);count++;
        }
        await tx.CommitAsync(ct);return count;
    }
    private async Task<int> ImportGdeltAsync(string connection,string query,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(query)||query.Length>100)throw new ArgumentException("Invalid news query");
        var url=$"https://api.gdeltproject.org/api/v2/doc/doc?query={Uri.EscapeDataString(query)}&mode=ArtList&format=json&maxrecords={Math.Clamp(options.MaxNewsPerQuery,1,100)}&sort=DateDesc";
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,ct);response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is > 2_000_000)throw new InvalidDataException("GDELT payload exceeds size cap");
        await using var input=await response.Content.ReadAsStreamAsync(ct);
        using var payload=new MemoryStream();var buffer=new byte[8192];int read;
        while((read=await input.ReadAsync(buffer,ct))>0){if(payload.Length+read>2_000_000)throw new InvalidDataException("GDELT payload exceeds size cap");await payload.WriteAsync(buffer.AsMemory(0,read),ct);}
        using var doc=JsonDocument.Parse(payload.ToArray());
        if(!doc.RootElement.TryGetProperty("articles",out var articles)||articles.ValueKind!=JsonValueKind.Array)return 0;
        await using var db=new SqliteConnection(connection);await db.OpenAsync(ct);await using var tx=await db.BeginTransactionAsync(ct);
        await using var cmd=db.CreateCommand();cmd.Transaction=(SqliteTransaction)tx;
        cmd.CommandText="INSERT OR IGNORE INTO external_news_candidates(id,title,url,source,published_utc,first_seen_utc,search_query) VALUES($id,$title,$url,$source,$pub,$seen,$q)";
        var id=cmd.Parameters.Add("$id",SqliteType.Text);var title=cmd.Parameters.Add("$title",SqliteType.Text);var page=cmd.Parameters.Add("$url",SqliteType.Text);var source=cmd.Parameters.Add("$source",SqliteType.Text);var pub=cmd.Parameters.Add("$pub",SqliteType.Text);var seen=cmd.Parameters.Add("$seen",SqliteType.Text);var q=cmd.Parameters.Add("$q",SqliteType.Text);cmd.Prepare();int count=0;
        foreach(var article in articles.EnumerateArray().Take(Math.Clamp(options.MaxNewsPerQuery,1,100)))
        {
            var link=Get(article,"url");if(!Uri.TryCreate(link,UriKind.Absolute,out var uri)||uri.Scheme!="https")continue;
            var published=Get(article,"seendate");var firstSeen=DateTimeOffset.UtcNow;
            if(!DateTimeOffset.TryParseExact(published,"yyyyMMdd'T'HHmmss'Z'",Inv,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out var timestamp)||timestamp>firstSeen)continue;
            id.Value=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));title.Value=Get(article,"title")[..Math.Min(Get(article,"title").Length,500)];page.Value=uri.AbsoluteUri;source.Value=Get(article,"domain");pub.Value=timestamp.ToString("O");seen.Value=firstSeen.ToString("O");q.Value=query;
            count+=await cmd.ExecuteNonQueryAsync(ct);
            if(!string.IsNullOrWhiteSpace((string)title.Value))
            {
                await using var snapshot=db.CreateCommand();snapshot.Transaction=(SqliteTransaction)tx;
                snapshot.CommandText="INSERT OR IGNORE INTO document_snapshots VALUES($id,$url,$text,$publisher,$published,$available,$available,'live-collection',$hash,'[]','[]','news-title')";
                var content=(string)title.Value;
                var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
                foreach(var pair in new (string,object)[]{("$id","gdelt-title:"+id.Value+":"+hash),("$url",uri.AbsoluteUri),("$text",content),("$publisher",uri.Host),("$published",timestamp.ToString("O")),("$available",firstSeen.ToString("O")),("$hash",hash)})snapshot.Parameters.AddWithValue(pair.Item1,pair.Item2);
                await snapshot.ExecuteNonQueryAsync(ct);
            }
        }
        await tx.CommitAsync(ct);return count;
    }
    private static string Get(JsonElement obj,string key)=>obj.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
}

public static class HistoricalPredictionEngine
{
    // Ex-post event impact analogues; NOT an estimate of the probability that a future event occurs.
    // All outcome windows must have closed strictly before the requested as-of instant.
    public static async Task<ScenarioPrediction> PredictAsync(HistoricalSqliteStore store,PredictionRequest request,CancellationToken ct)
    {
        if(request.HorizonBars<1||request.HorizonBars>60||request.MinimumSamples<3||request.MinimumSamples>1000)throw new ArgumentException("Invalid horizon or sample threshold");
        var asOf=request.AsOf??DateTimeOffset.UtcNow;
        if(asOf>DateTimeOffset.UtcNow.AddMinutes(1))throw new ArgumentException("Future as-of is not supported");
        var events=(await store.EventsAsync(asOf,ct)).Where(e=>e.Category.Equals(request.EventCategory,StringComparison.OrdinalIgnoreCase)).ToArray();
        var a=await store.BarsAsync(request.Symbol.ToUpperInvariant(),asOf,ct);
        var b=await store.BarsAsync(request.BenchmarkSymbol.ToUpperInvariant(),asOf,ct);
        var observations=new List<(string EventId,double Return)>();
        foreach(var ev in events)
        {
            var impacts=HistoricalAnalytics.CalculateImpacts(ev,a,b,[request.HorizonBars]);
            foreach(var impact in impacts.Where(i=>i.To<asOf))observations.Add((ev.Id,impact.AbnormalReturn));
        }
        if(observations.Count<request.MinimumSamples)throw new InvalidOperationException($"Insufficient independent event observations: {observations.Count}, minimum {request.MinimumSamples}. Import more historical events and bars; do not fabricate forecasts.");
        var sorted=observations.Select(x=>x.Return).Order().ToArray();
        static double Percentile(double[] data,double p){var position=p*(data.Length-1);var lo=(int)Math.Floor(position);var hi=(int)Math.Ceiling(position);return data[lo]+(data[hi]-data[lo])*(position-lo);}
        var mean=sorted.Average();
        return new(request.Symbol,request.EventCategory,request.HorizonBars,sorted.Length,mean,Percentile(sorted,.5),Percentile(sorted,.05),Percentile(sorted,.95),sorted.Count(x=>x<0)/(double)sorted.Length,mean,sorted,observations.Select(x=>x.EventId).ToArray(),"Descriptive conditional historical analogs, not calibrated future-event probabilities or investment advice. Event selection bias, confounding and nonstationarity apply.");
    }
}

public sealed class DataHubWorker(ExternalDataHub hub,DataHubOptions options,IConfiguration config,ILogger<DataHubWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(!options.Enabled){logger.LogInformation("External data synchronization disabled");return;}
        var connection=config["DataHub:ConnectionString"]??"Data Source=data/algtrader-industrial.db";
        using var timer=new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(60,options.IntervalMinutes)));
        do
        {
            try{var report=await hub.SynchronizeAsync(connection,stoppingToken);logger.LogInformation("Data sync: {Bars} bars {Macro} macro {News} news; {Errors} failures",report.Bars,report.MacroObservations,report.NewsCandidates,report.Errors.Length);}
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception e){logger.LogError(e,"Data sync cycle failed");}
        }while(await timer.WaitForNextTickAsync(stoppingToken));
    }
}

// GET-only transient retry; bounded attempts, cancellation-aware, no retry of non-idempotent operations.
public sealed class SafeGetRetryHandler:DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
    {
        if(request.Method!=HttpMethod.Get)return await base.SendAsync(request,ct);
        for(var attempt=0;attempt<3;attempt++)
        {
            HttpResponseMessage? response=null;
            try
            {
                response=await base.SendAsync(request,ct);
                if(response.IsSuccessStatusCode||response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)||attempt==2)return response;
                var wait=response.Headers.RetryAfter?.Delta??TimeSpan.FromMilliseconds(400*Math.Pow(2,attempt)+Random.Shared.Next(0,200));
                response.Dispose();await Task.Delay(wait>TimeSpan.FromSeconds(15)?TimeSpan.FromSeconds(15):wait,ct);
            }
            catch(HttpRequestException)when(attempt<2&&!ct.IsCancellationRequested)
            {
                response?.Dispose();await Task.Delay(TimeSpan.FromMilliseconds(400*Math.Pow(2,attempt)+Random.Shared.Next(0,200)),ct);
            }
        }
        throw new InvalidOperationException("Retry loop terminated unexpectedly");
    }
}

