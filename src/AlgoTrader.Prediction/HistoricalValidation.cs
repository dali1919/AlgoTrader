using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

// All timestamps are UTC. Signals are observable only from AvailableAt, not the event's occurrence.
public sealed record HistoricalSignal(string SignalId, string CaseId, DateTimeOffset AvailableAt,
    string Feature, double Value, string SourceUrl, DateTimeOffset? PublishedAt = null);
public sealed record HistoricalDecision(string Id, string CaseId, string Category, DateTimeOffset AsOf,
    DateTimeOffset OutcomeKnownAt, bool Occurred, double? ForwardAbnormalReturn,
    string[] FeatureNames, double[] Features);
public sealed record HistoricalPrice(string Symbol, DateTimeOffset Date, double AdjustedClose);
public sealed record HistoricalCase(string Id, string Name, string Category, DateTimeOffset EventDate,
    DateTimeOffset EarliestEvaluation, DateTimeOffset LatestEvaluation, string SourceUrl);
public sealed record WalkForwardFold(DateTimeOffset Cutoff, DateTimeOffset EvaluationStart, DateTimeOffset EvaluationEnd,
    int TrainingCount, int TestCount, double Brier, double BaselineBrier, double LogLoss,
    double StrategyReturn, double BuyAndHoldReturn, double MaxDrawdown, int Trades, string ModelStatus);
public sealed record HistoricalValidationResult(string Category, string DataSha256, int Instruments,
    int TotalDecisions, WalkForwardFold[] Folds, string[] Warnings);
public sealed record HistoricalValidationOptions(int MaxAssets = 500, int MinTraining = 30,
    int EmbargoDays = 7, double TransactionCostBps = 10, double PositionThreshold = 0.6,
    int EvaluationDays = 90);

public static class HistoricalValidation
{
    public static readonly HistoricalCase[] CaseStudies =
    [
        new("ukraine-2022", "Ukraine full-scale invasion", "armed-conflict", new(2022,2,24,0,0,0,TimeSpan.Zero), new(2021,11,1,0,0,0,TimeSpan.Zero),new(2022,2,23,0,0,0,TimeSpan.Zero),"https://commonslibrary.parliament.uk/research-briefings/cbp-9401/"),
        new("covid-2020", "COVID-19 pandemic declaration", "pandemic", new(2020,3,11,0,0,0,TimeSpan.Zero),new(2020,1,9,0,0,0,TimeSpan.Zero),new(2020,3,10,0,0,0,TimeSpan.Zero),"https://www.who.int/news/item/29-06-2020-COVIDtimeline"),
        new("iran-2026", "Iran conflict escalation", "armed-conflict",new(2026,2,28,0,0,0,TimeSpan.Zero),new(2026,1,1,0,0,0,TimeSpan.Zero),new(2026,2,27,0,0,0,TimeSpan.Zero),"https://theprint.in/world/oil-back-to-pre-war-levels-as-hormuz-traffic-rebounds-us-tries-to-reassure-gulf-allies/2969658/"),
        new("fed-2022", "Federal Reserve tightening", "monetary-tightening",new(2022,3,16,0,0,0,TimeSpan.Zero),new(2021,11,1,0,0,0,TimeSpan.Zero),new(2022,3,15,0,0,0,TimeSpan.Zero),"https://www.federalreserve.gov/monetarypolicy/fomccalendars.htm")
    ];

    public static HistoricalDecision[] BuildPointInTimeDecisions(
        IEnumerable<HistoricalDecision> decisions, IEnumerable<HistoricalSignal> signals)
    {
        var byCase = signals.GroupBy(s=>s.CaseId).ToDictionary(g=>g.Key,g=>g.ToArray(),StringComparer.Ordinal);
        return decisions.Select(d =>
        {
            if(d.FeatureNames.Length != d.Features.Length || d.FeatureNames.Length == 0)
                throw new ArgumentException("Feature names and values mismatch");
            if(d.AsOf > d.OutcomeKnownAt) throw new ArgumentException("Outcome precedes decision");
            if(d.Features.Any(v=>!double.IsFinite(v))) throw new ArgumentException("Non-finite feature");
            if(!byCase.TryGetValue(d.CaseId,out var evidence)) throw new InvalidOperationException($"No evidence for {d.CaseId}");
            for(int j=0;j<d.Features.Length;j++)
            {
                var matched=evidence.Where(s=>s.Feature==d.FeatureNames[j] && s.AvailableAt<=d.AsOf &&
                    (s.PublishedAt is null || s.PublishedAt<=d.AsOf) &&
                    Uri.TryCreate(s.SourceUrl,UriKind.Absolute,out var uri) && uri.Scheme=="https")
                    .OrderByDescending(s=>s.AvailableAt).FirstOrDefault();
                if(matched is null || Math.Abs(matched.Value-d.Features[j])>1e-10)
                    throw new InvalidOperationException($"Point-in-time evidence missing for {d.Id}:{d.FeatureNames[j]}");
            }
            return d;
        }).ToArray();
    }

    public static HistoricalValidationResult Run(string category, IEnumerable<HistoricalDecision> decisions,
        IEnumerable<HistoricalSignal> signals, IEnumerable<HistoricalPrice> prices,
        HistoricalValidationOptions? options=null)
    {
        var opt=options??new();
        if(opt.MaxAssets is < 1 or > 500 || opt.MinTraining<30 || opt.EmbargoDays<0 ||
            !double.IsFinite(opt.TransactionCostBps) || opt.TransactionCostBps is < 0 or >= 10000 || !double.IsFinite(opt.PositionThreshold) || opt.PositionThreshold is < 0 or > 1 || opt.EvaluationDays<7)
            throw new ArgumentOutOfRangeException(nameof(options));
        var rows=BuildPointInTimeDecisions(decisions,signals).Where(x=>x.Category==category)
            .OrderBy(x=>x.AsOf).ThenBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        if(rows.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length)throw new ArgumentException("Duplicate decision IDs");
        if(rows.Length==0)throw new InvalidOperationException("No real historical decisions imported");
        var featureNames=rows[0].FeatureNames;
        if(rows.Any(r=>!r.FeatureNames.SequenceEqual(featureNames)))throw new ArgumentException("Inconsistent feature schema");
        var bars=prices.OrderBy(x=>x.Symbol,StringComparer.Ordinal).ThenBy(x=>x.Date).ToArray();
        int instruments=bars.Select(x=>x.Symbol).Distinct(StringComparer.Ordinal).Count();
        if(instruments>opt.MaxAssets || instruments>500)throw new InvalidOperationException("500 asset hard limit exceeded");
        if(bars.Any(x=>!double.IsFinite(x.AdjustedClose)||x.AdjustedClose<=0)||
            bars.GroupBy(x=>(x.Symbol,x.Date)).Any(g=>g.Count()>1))throw new ArgumentException("Invalid or duplicate adjusted prices");
        var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",rows.Select(x=>$"{x.Id}|{x.AsOf:O}|{x.OutcomeKnownAt:O}|{string.Join(',',x.Features.Select(v=>v.ToString("R",CultureInfo.InvariantCulture)))}|{x.Occurred}")))));
        var folds=new List<WalkForwardFold>();var warnings=new List<string>();
        if(instruments==0)warnings.Add("No market prices supplied: strategy P&L unavailable");
        // Test blocks do not overlap; training requires labels matured strictly before cutoff minus embargo.
        var first=rows[0].AsOf.Date.AddDays(opt.EvaluationDays);
        var last=rows[^1].AsOf.Date;
        for(var start=first;start<=last;start=start.AddDays(opt.EvaluationDays))
        {
            var end=start.AddDays(opt.EvaluationDays);
            var training=rows.Where(r=>r.OutcomeKnownAt<start.AddDays(-opt.EmbargoDays) && r.AsOf<start).ToArray();
            var test=rows.Where(r=>r.AsOf>=start && r.AsOf<end).ToArray();
            if(training.Length<opt.MinTraining || test.Length==0)continue;
            // Trainer itself reserves a tail validation set from training; never train using this test fold.
            ModelArtifact model;
            try { model=EventProbabilityTrainer.Train(category,training.Select(ToFeatureRow),start.AddTicks(-1),
                new TrainingOptions(MinimumSamples:opt.MinTraining,EmbargoDays:opt.EmbargoDays)); }
            catch(InvalidOperationException ex) { warnings.Add($"Fold {start:yyyy-MM-dd}: {ex.Message}");continue; }
            var p=test.Select(r=>EventProbabilityTrainer.Forecast(model,r.AsOf,r.Features).Probability).ToArray();
            var baseline=Math.Clamp(training.Average(r=>r.Occurred?1.0:0.0),0,1);
            var report=EventProbabilityTrainer.Evaluate(test.Select(r=>r.Occurred).ToArray(),p,baseline);
            // Trading proxy uses the FIRST symbol, next observed close -> following observed close.
            // It is NOT a full OMS or market-open execution simulation.
            var symbol=bars.Select(b=>b.Symbol).FirstOrDefault();
            var series=bars.Where(b=>b.Symbol==symbol).ToArray();
            double equity=1,hold=1,peak=1,maxDd=0;int trades=0;bool invested=false;
            // Process each market interval once. Execute the latest observable decision
            // at the next close, then hold until the next close; never cross the fold boundary.
            int decisionIndex=0; bool desired=false;
            for(int bar=0;bar+1<series.Length;bar++)
            {
                if(series[bar].Date<start || series[bar+1].Date>=end)continue;
                bool hasDecision=false;
                while(decisionIndex<test.Length && test[decisionIndex].AsOf<series[bar].Date)
                {desired=p[decisionIndex]>=opt.PositionThreshold;decisionIndex++;hasDecision=true;}
                if(decisionIndex==0)continue;
                if(hasDecision && desired!=invested){equity*=1-opt.TransactionCostBps/10000.0;trades++;invested=desired;}
                var ret=series[bar+1].AdjustedClose/series[bar].AdjustedClose;
                if(invested)equity*=ret;
                hold*=ret;
                peak=Math.Max(peak,equity);maxDd=Math.Max(maxDd,1-equity/peak);
            }
            if(invested){equity*=1-opt.TransactionCostBps/10000.0;trades++;maxDd=Math.Max(maxDd,1-equity/peak);}
            folds.Add(new(start.AddTicks(-1),start,end,training.Length,test.Length,report.Brier,report.BaselineBrier,
                report.LogLoss,equity-1,hold-1,maxDd,trades,model.Status));
        }
        if(folds.Count==0)warnings.Add("No eligible out-of-sample folds: insufficient matured historical data");
        warnings.Add("Retrospective case dates are evaluation anchors, not training examples or evidence of predictive skill");
        warnings.Add("Trading proxy is illustrative; liquidity, spreads, calendars and execution need dedicated validation");
        return new(category,digest,instruments,rows.Length,folds.ToArray(),warnings.ToArray());
    }
    private static EventFeatureRow ToFeatureRow(HistoricalDecision x)=>new(x.Id,x.AsOf,x.OutcomeKnownAt,x.Category,x.Features,x.Occurred,x.ForwardAbnormalReturn);
}
