using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

// This pipeline does not know names or dates of crises. All timestamps are UTC instants.
public sealed record ResearchDocument(string Id, string Url, DateTimeOffset PublishedAt,
    DateTimeOffset FirstSeenAt, string Text, string Publisher, bool Verified = false, string[]? RelatedSymbols = null, string Kind = "article", EvidenceClaim[]? Claims = null);
public sealed record ResearchSignal(string DocumentId, string Feature, double Strength,
    DateTimeOffset AvailableAt, string Url, bool Verified, string? ClusterId = null, string[]? RelatedSymbols = null, string Status = "reported");
public sealed record SignalVocabulary(int MinimumDocuments = 3, int MaximumFeatures = 64,
    int MaximumTermsPerDocument = 80);
public sealed record ResearchCase(string ShockId, string Symbol, DateTimeOffset At, double Return,
    string[] PriorDocumentIds, string[] PriorFeatures);
public sealed record RetrospectiveStudy(DiscoveryReport Discovery, ResearchCase[] Cases,
    ResearchSignal[] Signals, string[] SelectedFeatures, string[] Warnings);
public sealed record ForwardSample(string Id, string Symbol, DateTimeOffset AsOf,
    DateTimeOffset OutcomeKnownAt, double[] Features, bool ShockWithinHorizon,
    double? ForwardLogReturn);
public sealed record WalkForwardPoint(string Id, string Symbol, DateTimeOffset AsOf,
    DateTimeOffset ModelCutoff, double Probability, double Baseline,
    bool Outcome, double? ActualForwardReturn, double? ConditionalImpact,
    string[] EvidenceIds, double? ExpectedReturn = null);
public sealed record WalkForwardSummary(int Count, double? Brier, double? BaselineBrier,
    double? LogLoss, double? ForecastImpactMae, double? BaselineImpactMae,
    int TrainedModels, string[] Warnings);
public sealed record DiscoveryLearningReport(RetrospectiveStudy PhaseA,
    WalkForwardPoint[] PhaseB, WalkForwardSummary Validation, ModelComparison[]? Comparisons = null);
public sealed record LearningSettings(int MaxAssets = 500, int PrecursorDays = 30,
    int ForecastDays = 10, int StepDays = 10, int MinimumTrainingRows = 100,
    int EmbargoDays = 10, int MinimumDocumentFrequency = 3,
    int MaximumFeatures = 32, int MinimumTestRows = 20,
    double ShockThreshold = 4.0, int Lookback = 90, int MinHistory = 40,
    ShockTarget Target = ShockTarget.Downside, FeatureSet Features = FeatureSet.Combined, DateTimeOffset? FrozenTrainingCutoff = null);


public enum ShockTarget { Downside, Upside, Either }
public enum FeatureSet { MarketOnly, NewsOnly, Combined }
public sealed record EvidenceClaim(string Topic, string Direction, string Evidence, string Status = "reported");
public sealed record ModelComparison(FeatureSet Features, WalkForwardSummary Validation);

public static class ResearchSignalExtractor
{
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal) {
        "about","after","again","against","also","been","before","being","between","could","from","have","into","more","most","over","that","their","there","these","this","those","through","under","until","were","what","when","where","which","while","with","would","will","your","than","then","they","them","pour","dans","avec","mais","sont","plus","cette","comme","leurs","apres","avant","entre","nous","vous","dont","elle","elles","ainsi","tout","tous","sans","chez","fait","fois","parce","sur","une","des","les","aux","est","the","and","for","not","are","was","has","had","its","our","his","her","can","may","une","par","qui","que","pas","ces","ses" };
    public static ResearchSignal[] Extract(IEnumerable<ResearchDocument> documents, DateTimeOffset asOf,
        SignalVocabulary? options = null)
    {
        var cfg = options ?? new();
        if (cfg.MinimumDocuments < 1 || cfg.MaximumFeatures is < 1 or > 128 || cfg.MaximumTermsPerDocument < 1)
            throw new ArgumentOutOfRangeException(nameof(options));
        var docs = documents.Where(x => x.PublishedAt <= asOf && x.FirstSeenAt <= asOf && x.Kind != "gdelt-metadata").ToArray();
        Validate(docs);
        var terms = docs.Select(d => (Document: d, Tokens: Tokens(d.Text).Distinct(StringComparer.Ordinal)
            .Take(cfg.MaximumTermsPerDocument).ToArray())).ToArray();
        var vocabulary = terms.SelectMany(x => x.Tokens).GroupBy(x => x, StringComparer.Ordinal)
            .Where(g => g.Count() >= cfg.MinimumDocuments && g.Count() < docs.Length * 0.85)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(cfg.MaximumFeatures).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return Transform(docs, vocabulary.ToArray(), asOf);
    }
    // Vocabulary is fitted on training documents only; transformation accepts newly arriving documents.
    public static ResearchSignal[] Transform(IEnumerable<ResearchDocument> documents, string[] vocabulary, DateTimeOffset asOf)
    {
        var docs = documents.Where(d => d.PublishedAt <= asOf && d.FirstSeenAt <= asOf && d.Kind != "gdelt-metadata")
            .OrderBy(d => d.FirstSeenAt).ThenBy(d => d.Id, StringComparer.Ordinal).ToArray();
        Validate(docs);
        var clusters = SemanticEvidenceClustering.Cluster(docs, asOf,new SemanticEvidenceOptions(MaximumDocuments:100000));
        var clusterById = clusters.SelectMany(c => c.DocumentIds.Select(id => (id, c.Id))).ToDictionary(x => x.id, x => x.Id);
        return docs.SelectMany(d => Tokens(d.Text).Distinct(StringComparer.Ordinal).Where(t => vocabulary.Contains(t, StringComparer.Ordinal))
            .Select(t => new ResearchSignal(d.Id, t, 1, Max(d.PublishedAt, d.FirstSeenAt), d.Url, d.Verified,
                clusterById[d.Id], d.RelatedSymbols, "reported"))
            .Concat((d.Claims ?? []).Select(c => new ResearchSignal(d.Id, "claim:" + c.Topic + ":" + c.Direction, 1,
                Max(d.PublishedAt,d.FirstSeenAt),d.Url,d.Verified,clusterById[d.Id],d.RelatedSymbols,c.Status)))).ToArray();
    }
    public static void Validate(IReadOnlyCollection<ResearchDocument> docs)
    {
        if (docs.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != docs.Count ||
            docs.Any(x => string.IsNullOrWhiteSpace(x.Id) || string.IsNullOrWhiteSpace(x.Text) ||
            x.Text.Length > 200_000 || x.FirstSeenAt < x.PublishedAt ||
            !Uri.TryCreate(x.Url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Invalid, duplicate or temporally inconsistent research document");
        foreach(var d in docs)
        foreach(var claim in d.Claims ?? [])
            if(string.IsNullOrWhiteSpace(claim.Evidence) || !d.Text.Contains(claim.Evidence,StringComparison.Ordinal) ||
               string.IsNullOrWhiteSpace(claim.Topic) || claim.Direction is not ("up" or "down" or "neutral" or "mixed") ||
               claim.Status is not ("reported" or "rumor" or "denied" or "confirmed"))
                throw new ArgumentException("Invalid structured evidence claim");
    }
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;
    private static IEnumerable<string> Tokens(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Append(' '))
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0) {
                var token = sb.ToString(); sb.Clear();
                if (token.Length is >= 4 and <= 28 && !Stop.Contains(token) && !token.All(char.IsDigit)) yield return token;
            }
        }
    }
}

public static class DiscoveryLearningPipeline
{
    public static DiscoveryLearningReport Run(IEnumerable<MarketObservation> observations,
        IEnumerable<ResearchDocument> documents, DateTimeOffset cutoff, LearningSettings? options = null)
    {
        var cfg = options ?? new();
        if (cfg.MaxAssets is < 1 or > 500 || cfg.PrecursorDays is < 1 or > 365 || cfg.ForecastDays is < 1 or > 90 ||
            cfg.StepDays is < 1 or > 90 || cfg.MinimumTrainingRows < 30 || cfg.EmbargoDays is < 0 or > 365 ||
            cfg.MinimumTestRows < 1 || cfg.MinimumDocumentFrequency < 1 || cfg.MaximumFeatures is < 1 or > 128 ||
            !Enum.IsDefined(cfg.Target) || !Enum.IsDefined(cfg.Features) || !double.IsFinite(cfg.ShockThreshold))
            throw new ArgumentOutOfRangeException(nameof(options));
        var prices = observations.Where(x => x.At <= cutoff).OrderBy(x=>x.Symbol,StringComparer.Ordinal).ThenBy(x=>x.At).ToArray();
        var docs = documents.Where(x => x.PublishedAt <= cutoff && x.FirstSeenAt <= cutoff && x.Kind != "gdelt-metadata").ToArray();
        ResearchSignalExtractor.Validate(docs);
        var discovery = UnsupervisedMarketDiscovery.Analyze(prices, [], cutoff,
            new DiscoverySettings(cfg.MaxAssets,cfg.Lookback,cfg.MinHistory,cfg.ShockThreshold,cfg.PrecursorDays,cfg.ForecastDays,cfg.EmbargoDays));
        var exploratory = ResearchSignalExtractor.Extract(docs, cutoff,new(cfg.MinimumDocumentFrequency,cfg.MaximumFeatures));
        var cases = discovery.Shocks.Select(shock => {
            var prior = Relevant(exploratory,shock.Symbol,shock.At.AddTicks(-1),cfg.PrecursorDays).ToArray();
            return new ResearchCase(shock.Id,shock.Symbol,shock.At,shock.Return,
                prior.Select(x=>x.DocumentId).Distinct().ToArray(),prior.Select(x=>x.Feature).Distinct().ToArray());
        }).ToArray();
        var phaseA = new RetrospectiveStudy(discovery,cases,exploratory,exploratory.Select(x=>x.Feature).Distinct().ToArray(),
            ["Exploratory retrospective associations are hypotheses, not causal evidence."]);
        var series = prices.GroupBy(x=>x.Symbol,StringComparer.Ordinal).ToDictionary(g=>g.Key,g=>g.ToArray(),StringComparer.Ordinal);
        var days = prices.Select(x=>x.At).Distinct().Order().ToArray();
        var predictions = Enum.GetValues<FeatureSet>().ToDictionary(x=>x,_=>new List<WalkForwardPoint>());
        int models=0;
        for(int anchor=cfg.MinimumTrainingRows;anchor<days.Length;anchor+=cfg.StepDays)
        {
            var blockAt=days[anchor];
            if(cfg.FrozenTrainingCutoff.HasValue && blockAt<=cfg.FrozenTrainingCutoff.Value)continue;
            var trainAt=cfg.FrozenTrainingCutoff??blockAt;
            var vocabulary=ResearchSignalExtractor.Extract(docs,trainAt,new(cfg.MinimumDocumentFrequency,cfg.MaximumFeatures))
                .Select(x=>x.Feature).Distinct().Order(StringComparer.Ordinal).ToArray();
            var testDays=days.Skip(anchor).Take(cfg.StepDays).Where(d=>d.AddDays(cfg.ForecastDays)<=cutoff).ToArray();
            if(testDays.Length==0)continue;
            // Transform the frozen vocabulary using information available during the test block.
            // Cluster assignment is chronological; each sample filters all source/claim timestamps again.
            var signals=ResearchSignalExtractor.Transform(docs,vocabulary,testDays[^1]);
            var trainDays=days.Where(d=>d.AddDays(cfg.ForecastDays+cfg.EmbargoDays)<trainAt).ToArray();
            var training=BuildSamples(series,trainDays,signals,vocabulary,cfg,trainAt,true);
            if(training.Count<cfg.MinimumTrainingRows || training.Count(x=>x.ShockWithinHorizon)<3 || training.Count(x=>!x.ShockWithinHorizon)<3)continue;
            var testing=BuildSamples(series,testDays,signals,vocabulary,cfg,cutoff,false);
            if(testing.Count==0)continue;
            double baseline=training.Average(x=>x.ShockWithinHorizon?1d:0d);
            var positive=training.Where(x=>x.ShockWithinHorizon).Select(x=>x.ForwardLogReturn!.Value).ToArray();
            var negative=training.Where(x=>!x.ShockWithinHorizon).Select(x=>x.ForwardLogReturn!.Value).ToArray();
            double? impact=positive.Length>=10?positive.Average():null;
            foreach(var mode in Enum.GetValues<FeatureSet>())
            {
                double[] Select(double[] f)=>mode switch { FeatureSet.MarketOnly=>f[..4],FeatureSet.NewsOnly=>f[4..],_=>f };
                var modeTraining=training.Select(t=>t with {Features=Select(t.Features)}).ToList();
                var classifier=Fit(modeTraining,modeTraining[0].Features.Length);
                foreach(var row in testing)
                {
                    var p=classifier.Predict(Select(row.Features));
                    var evidence=Relevant(signals,row.Symbol,row.AsOf,cfg.PrecursorDays).Select(s=>s.DocumentId).Distinct().ToArray();
                    predictions[mode].Add(new(row.Id,row.Symbol,row.AsOf,trainAt,p,baseline,row.ShockWithinHorizon,row.ForwardLogReturn,
                        impact,evidence,impact.HasValue?p*impact.Value+(1-p)*negative.Average():null));
                }
            }
            models++;
        }
        var warnings = new List<string> {
            "Targets use calendar-day horizons; StepDays counts observed timestamps. No intraday execution is inferred.",
            "Overlapping horizons and correlated assets are dependent samples; counts are not independent event counts.",
            "The supplied universe is fixed: historical membership and corporate-action/price-adjustment provenance must be validated.",
            "Modern language models may contain retrospective knowledge; historical text extraction is not proof of predictive skill.",
            "Clusters approximate textual similarity; multiple publishers are not proof of independent sources or truth." };
        var comparisons=predictions.Select(kv=>new ModelComparison(kv.Key,Summarize(kv.Value,models,cfg,warnings))).ToArray();
        var selected=predictions[cfg.Features];
        return new(phaseA,selected.ToArray(),comparisons.Single(c=>c.Features==cfg.Features).Validation,comparisons);
    }
    private static WalkForwardSummary Summarize(List<WalkForwardPoint> rows,int models,LearningSettings cfg,List<string> common)
    {
        var warnings=common.ToList();
        if(rows.Count<cfg.MinimumTestRows)warnings.Add("Insufficient out-of-sample observations; no model promotion permitted.");
        if(rows.Count==0)return new(0,null,null,null,null,null,models,warnings.ToArray());
        var impacted=rows.Where(x=>x.ExpectedReturn.HasValue&&x.ActualForwardReturn.HasValue).ToArray();
        return new(rows.Count,rows.Average(x=>Math.Pow(x.Probability-(x.Outcome?1:0),2)),
            rows.Average(x=>Math.Pow(x.Baseline-(x.Outcome?1:0),2)),
            rows.Average(x=>-(x.Outcome?Math.Log(Math.Clamp(x.Probability,1e-12,1-1e-12)):Math.Log(1-Math.Clamp(x.Probability,1e-12,1-1e-12)))),
            impacted.Length==0?null:impacted.Average(x=>Math.Abs(x.ExpectedReturn!.Value-x.ActualForwardReturn!.Value)),
            null,models,warnings.ToArray());
    }
    private static IEnumerable<ResearchSignal> Relevant(ResearchSignal[] signals,string symbol,DateTimeOffset asOf,int days)
        =>signals.Where(s=>s.AvailableAt<=asOf && s.AvailableAt>=asOf.AddDays(-days) &&
            (s.RelatedSymbols is null || s.RelatedSymbols.Length==0 || s.RelatedSymbols.Contains(symbol,StringComparer.OrdinalIgnoreCase)));

    // Public deterministic feature builder allows prospective use and independent leakage regression tests.
    public static double[] BuildFeatures(MarketObservation[] history,ResearchSignal[] signals,string[] vocabulary,
        string symbol,DateTimeOffset asOf,int precursorDays=30)
    {
        var past=history.Where(x=>x.At<=asOf&&x.Symbol==symbol).OrderBy(x=>x.At).TakeLast(91).ToArray();
        if(past.Length<2)throw new ArgumentException("At least two historical prices required");
        var returns=past.Zip(past.Skip(1),(a,b)=>Math.Log(b.AdjustedClose/a.AdjustedClose)).ToArray();
        var mean=returns.Average();var vol=Math.Sqrt(returns.Average(x=>Math.Pow(x-mean,2)));
        var market=new[]{returns[^1],returns.TakeLast(5).Sum(),vol,past[^1].AdjustedClose/past.Max(x=>x.AdjustedClose)-1};
        var evidence=Relevant(signals,symbol,asOf,precursorDays).ToArray();
        double Count(IEnumerable<ResearchSignal> xs)=>Math.Log(1+xs.Select(x=>x.ClusterId??x.DocumentId).Distinct().Count());
        var text=vocabulary.Select(v=>Count(evidence.Where(x=>x.Feature==v))).ToArray();
        // Always present: clustered coverage, downside/upside claims, rumors and denials.
        var structured=new[]{Count(evidence),Count(evidence.Where(x=>x.Feature.EndsWith(":down",StringComparison.Ordinal)&&x.Status!="denied")),
            Count(evidence.Where(x=>x.Feature.EndsWith(":up",StringComparison.Ordinal)&&x.Status!="denied")),
            Count(evidence.Where(x=>x.Status=="rumor")),Count(evidence.Where(x=>x.Status=="denied"))};
        return market.Concat(text).Concat(structured).ToArray();
    }
    private static List<ForwardSample> BuildSamples(Dictionary<string,MarketObservation[]> series,IEnumerable<DateTimeOffset> days,
        ResearchSignal[] signals,string[] vocabulary,LearningSettings cfg,DateTimeOffset knownAt,bool training)
    {
        var result=new List<ForwardSample>();
        foreach(var day in days)
        foreach(var (symbol,prices) in series)
        {
            int i=Array.FindLastIndex(prices,x=>x.At<=day);
            if(i<cfg.MinHistory+1||i>=prices.Length-1||prices[i].At!=day)continue;
            var maturity=day.AddDays(cfg.ForecastDays);
            // Require observed coverage through the full horizon, never label a partial future window.
            if(maturity>knownAt || prices[^1].At<maturity || (training&&maturity.AddDays(cfg.EmbargoDays)>=knownAt))continue;
            int last=Array.FindLastIndex(prices,x=>x.At<=maturity);
            if(last<=i)continue;
            var past=prices.Skip(Math.Max(0,i-cfg.Lookback)).Take(i-Math.Max(0,i-cfg.Lookback)+1).ToArray();
            var r=past.Zip(past.Skip(1),(a,b)=>Math.Log(b.AdjustedClose/a.AdjustedClose)).ToArray();
            static double Median(double[] x){Array.Sort(x);return x.Length%2==0?(x[x.Length/2-1]+x[x.Length/2])/2:x[x.Length/2];}
            var median=Median(r.ToArray());var scale=Math.Max(1.4826*Median(r.Select(x=>Math.Abs(x-median)).ToArray()),1e-4);
            bool shock=false;
            for(int j=i+1;j<=last;j++)
            {
                var z=(Math.Log(prices[j].AdjustedClose/prices[j-1].AdjustedClose)-median)/scale;
                if(cfg.Target switch {ShockTarget.Downside=>z<=-cfg.ShockThreshold,ShockTarget.Upside=>z>=cfg.ShockThreshold,_=>Math.Abs(z)>=cfg.ShockThreshold}){shock=true;break;}
            }
            result.Add(new($"{symbol}:{day:O}",symbol,day,maturity,BuildFeatures(past,signals,vocabulary,symbol,day,cfg.PrecursorDays),
                shock,Math.Log(prices[last].AdjustedClose/prices[i].AdjustedClose)));
        }
        return result;
    }
    private sealed class Classifier
    {
        public double[] Weights { get; }
        public double[] Means { get; }
        public double[] Scales { get; }
        public Classifier(double[] w,double[] means,double[] scales) { Weights=w;Means=means;Scales=scales; }
        public double Predict(double[] x) {
            double z=Weights[0];
            for(int i=0;i<x.Length;i++) z+=Weights[i+1]*(x[i]-Means[i])/Scales[i];
            return z>=0 ? 1/(1+Math.Exp(-z)) : Math.Exp(z)/(1+Math.Exp(z));
        }
    }
    private static Classifier Fit(List<ForwardSample> samples, int n)
    {
        var means = Enumerable.Range(0,n).Select(j=>samples.Average(x=>x.Features[j])).ToArray();
        var scales = Enumerable.Range(0,n).Select(j=>Math.Max(1e-6,Math.Sqrt(samples.Average(x=>Math.Pow(x.Features[j]-means[j],2))))).ToArray();
        var weights=new double[n+1];
        var prevalence=Math.Clamp(samples.Average(x=>x.ShockWithinHorizon?1.0:0.0),1e-5,1-1e-5);
        weights[0]=Math.Log(prevalence/(1-prevalence));
        var model=new Classifier(weights,means,scales);
        for(int epoch=0;epoch<180;epoch++) {
            var gradients=new double[n+1];
            foreach(var x in samples) {
                var delta=model.Predict(x.Features)-(x.ShockWithinHorizon?1:0);
                gradients[0]+=delta;
                for(int j=0;j<n;j++) gradients[j+1]+=delta*(x.Features[j]-means[j])/scales[j];
            }
            weights[0]-=0.05*gradients[0]/samples.Count;
            for(int j=0;j<n;j++) weights[j+1]-=0.05*(gradients[j+1]/samples.Count+0.02*weights[j+1]);
        }
        return model;
    }
}

