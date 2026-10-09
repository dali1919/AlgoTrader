using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

// This pipeline does not know names or dates of crises. All timestamps are UTC instants.
public sealed record ResearchDocument(string Id, string Url, DateTimeOffset PublishedAt,
    DateTimeOffset FirstSeenAt, string Text, string Publisher, bool Verified = false);
public sealed record ResearchSignal(string DocumentId, string Feature, double Strength,
    DateTimeOffset AvailableAt, string Url, bool Verified);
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
    string[] EvidenceIds);
public sealed record WalkForwardSummary(int Count, double Brier, double BaselineBrier,
    double LogLoss, double? ForecastImpactMae, double? BaselineImpactMae,
    int TrainedModels, string[] Warnings);
public sealed record DiscoveryLearningReport(RetrospectiveStudy PhaseA,
    WalkForwardPoint[] PhaseB, WalkForwardSummary Validation);
public sealed record LearningSettings(int MaxAssets = 500, int PrecursorDays = 30,
    int ForecastDays = 10, int StepDays = 10, int MinimumTrainingRows = 100,
    int EmbargoDays = 10, int MinimumDocumentFrequency = 3,
    int MaximumFeatures = 32, int MinimumTestRows = 20,
    double ShockThreshold = 4.0, int Lookback = 90, int MinHistory = 40);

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
        var docs = documents.Where(x => x.PublishedAt <= asOf && x.FirstSeenAt <= asOf).ToArray();
        Validate(docs);
        var terms = docs.Select(d => (Document: d, Tokens: Tokens(d.Text).Distinct(StringComparer.Ordinal)
            .Take(cfg.MaximumTermsPerDocument).ToArray())).ToArray();
        var vocabulary = terms.SelectMany(x => x.Tokens).GroupBy(x => x, StringComparer.Ordinal)
            .Where(g => g.Count() >= cfg.MinimumDocuments && g.Count() < docs.Length * 0.85)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(cfg.MaximumFeatures).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        return terms.SelectMany(t => t.Tokens.Where(vocabulary.Contains).Select(token =>
            new ResearchSignal(t.Document.Id, token, 1.0, Max(t.Document.PublishedAt, t.Document.FirstSeenAt),
                t.Document.Url, t.Document.Verified))).ToArray();
    }
    public static void Validate(IReadOnlyCollection<ResearchDocument> docs)
    {
        if (docs.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != docs.Count ||
            docs.Any(x => string.IsNullOrWhiteSpace(x.Id) || string.IsNullOrWhiteSpace(x.Text) ||
            x.Text.Length > 200_000 || x.FirstSeenAt < x.PublishedAt ||
            !Uri.TryCreate(x.Url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Invalid, duplicate or temporally inconsistent research document");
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
        if (cfg.MaxAssets is < 1 or > 500 || cfg.PrecursorDays < 1 || cfg.ForecastDays < 1 ||
            cfg.StepDays < 1 || cfg.MinimumTrainingRows < 30 || cfg.EmbargoDays < 0 ||
            cfg.MinimumTestRows < 1 || cfg.MinimumDocumentFrequency < 1 || cfg.MaximumFeatures is < 1 or > 128)
            throw new ArgumentOutOfRangeException(nameof(options));
        var prices = observations.Where(x => x.At <= cutoff).ToArray();
        var docs = documents.Where(x => x.PublishedAt <= cutoff && x.FirstSeenAt <= cutoff).ToArray();
        ResearchSignalExtractor.Validate(docs);
        var discovery = UnsupervisedMarketDiscovery.Analyze(prices, Array.Empty<DiscoveryEvidenceObservation>(), cutoff,
            new DiscoverySettings(cfg.MaxAssets, cfg.Lookback, cfg.MinHistory, cfg.ShockThreshold,
                cfg.PrecursorDays, cfg.ForecastDays, cfg.EmbargoDays));
        // Phase A: discover shocks first; mine only evidence published AND first seen before each shock.
        // Vocabulary is fitted exclusively in the training period for each Phase B fold (below).
        var exploratorySignals = ResearchSignalExtractor.Extract(docs, cutoff,
            new SignalVocabulary(cfg.MinimumDocumentFrequency, cfg.MaximumFeatures));
        var cases = discovery.Shocks.Select(shock => {
            var relevant = exploratorySignals.Where(s => s.AvailableAt < shock.At &&
                s.AvailableAt >= shock.At.AddDays(-cfg.PrecursorDays)).ToArray();
            return new ResearchCase(shock.Id, shock.Symbol, shock.At, shock.Return,
                relevant.Select(x => x.DocumentId).Distinct(StringComparer.Ordinal).ToArray(),
                relevant.Select(x => x.Feature).Distinct(StringComparer.Ordinal).ToArray());
        }).ToArray();
        var phaseA = new RetrospectiveStudy(discovery, cases, exploratorySignals,
            exploratorySignals.Select(x => x.Feature).Distinct(StringComparer.Ordinal).OrderBy(x => x).ToArray(),
            new[] { "Phase A is hypothesis generation only; explanations are not causal proof.",
                "Historical archives must preserve first-seen timestamps; retrospective indexing can create hindsight bias." });
        // Phase B: frozen chronological folds. At each cutoff vocabulary, labels and weights are refitted
        // only on documents/returns available at that cutoff. No hindsight feature selection.
        var sorted = prices.GroupBy(x => x.Symbol, StringComparer.Ordinal).ToDictionary(g => g.Key,
            g => g.OrderBy(x => x.At).ToArray(), StringComparer.Ordinal);
        var allDays = prices.Select(x => x.At).Distinct().OrderBy(x => x).ToArray();
        var testPoints = new List<WalkForwardPoint>();
        int models = 0;
        for (int anchor = cfg.MinimumTrainingRows; anchor < allDays.Length; anchor += cfg.StepDays)
        {
            var trainingCutoff = allDays[anchor];
            var foldDocs = docs.Where(d => d.PublishedAt <= trainingCutoff && d.FirstSeenAt <= trainingCutoff).ToArray();
            var foldSignals = ResearchSignalExtractor.Extract(foldDocs, trainingCutoff,
                new SignalVocabulary(cfg.MinimumDocumentFrequency, cfg.MaximumFeatures));
            var vocabulary = foldSignals.Select(x => x.Feature).Distinct(StringComparer.Ordinal).OrderBy(x => x).ToArray();
            if (vocabulary.Length == 0) continue;
            var eligible = allDays.Where(d => d.AddDays(cfg.ForecastDays + cfg.EmbargoDays) < trainingCutoff).ToArray();
            var training = BuildSamples(sorted, eligible, foldSignals, vocabulary, cfg, trainingCutoff, true);
            if (training.Count < cfg.MinimumTrainingRows || training.Count(x => x.ShockWithinHorizon) < 3 ||
                training.Count(x => !x.ShockWithinHorizon) < 3) continue;
            // Avoid EventProbabilityTrainer's internal random split; fit only on matured past observations.
            var classifier = Fit(training, vocabulary.Length);
            var baseline = training.Average(x => x.ShockWithinHorizon ? 1.0 : 0.0);
            var impact = training.Where(x => x.ShockWithinHorizon && x.ForwardLogReturn.HasValue)
                .Select(x => x.ForwardLogReturn!.Value).ToArray();
            double? conditionalImpact = impact.Length >= 10 ? impact.Average() : null;
            var testingDays = allDays.Skip(anchor).Take(cfg.StepDays)
                .Where(d => d.AddDays(cfg.ForecastDays) <= cutoff).ToArray();
            var testing = BuildSamples(sorted, testingDays, foldSignals, vocabulary, cfg, cutoff, false);
            foreach (var row in testing)
            {
                var p = classifier.Predict(row.Features);
                var ids = foldSignals.Where(s => s.AvailableAt <= row.AsOf &&
                    s.AvailableAt >= row.AsOf.AddDays(-cfg.PrecursorDays) &&
                    vocabulary.Contains(s.Feature, StringComparer.Ordinal))
                    .Select(s => s.DocumentId).Distinct(StringComparer.Ordinal).ToArray();
                testPoints.Add(new WalkForwardPoint(row.Id, row.Symbol, row.AsOf, trainingCutoff,
                    p, baseline, row.ShockWithinHorizon, row.ForwardLogReturn, conditionalImpact, ids));
            }
            models++;
        }
        var scored = testPoints.ToArray();
        var warnings = new List<string> { "Out-of-sample scores do not establish economic causation or profitability.",
            "Vocabulary is fitted per fold; labels mature before training; overlapping outcomes remain statistically dependent.",
            "Unverified documents may contain rumors; no source credibility model or archive retrieval is included." };
        if (scored.Length < cfg.MinimumTestRows) warnings.Add("Insufficient out-of-sample test observations.");
        if (scored.Length == 0) warnings.Add("No eligible walk-forward predictions; obtain longer history and richer archived evidence.");
        double brier = scored.Length == 0 ? double.NaN : scored.Average(x => Math.Pow(x.Probability - (x.Outcome ? 1 : 0), 2));
        double baseBrier = scored.Length == 0 ? double.NaN : scored.Average(x => Math.Pow(x.Baseline - (x.Outcome ? 1 : 0), 2));
        double loss = scored.Length == 0 ? double.NaN : scored.Average(x => -(x.Outcome ? Math.Log(Math.Clamp(x.Probability,1e-12,1-1e-12)) : Math.Log(1-Math.Clamp(x.Probability,1e-12,1-1e-12))));
        var impacted = scored.Where(x => x.ConditionalImpact.HasValue && x.ActualForwardReturn.HasValue).ToArray();
        double? mae = impacted.Length == 0 ? null : impacted.Average(x => Math.Abs(x.Probability * x.ConditionalImpact!.Value - x.ActualForwardReturn!.Value));
        double? baselineMae = impacted.Length == 0 ? null : impacted.Average(x => Math.Abs(x.Baseline * x.ConditionalImpact!.Value - x.ActualForwardReturn!.Value));
        return new(phaseA, scored, new(scored.Length, brier, baseBrier, loss, mae, baselineMae, models, warnings.ToArray()));
    }

    private static List<ForwardSample> BuildSamples(Dictionary<string, MarketObservation[]> series,
        IEnumerable<DateTimeOffset> days, ResearchSignal[] signals, string[] vocabulary,
        LearningSettings cfg, DateTimeOffset knownAt, bool training)
    {
        var result = new List<ForwardSample>();
        foreach (var day in days)
        foreach (var (symbol, prices) in series)
        {
            var currentIndex = Array.FindLastIndex(prices, x => x.At <= day);
            if (currentIndex < cfg.MinHistory + 1 || currentIndex >= prices.Length - 1) continue;
            var current = prices[currentIndex];
            if (current.At != day) continue;
            int lastIndex = Array.FindLastIndex(prices, x => x.At <= day.AddDays(cfg.ForecastDays));
            if (lastIndex <= currentIndex || prices[lastIndex].At > knownAt ||
                (training && day.AddDays(cfg.ForecastDays + cfg.EmbargoDays) >= knownAt)) continue;
            var history = prices.Skip(Math.Max(0, currentIndex - cfg.Lookback - 1))
                .Take(currentIndex - Math.Max(0, currentIndex - cfg.Lookback - 1) + 1).ToArray();
            var returns = Enumerable.Range(1, history.Length - 1)
                .Select(i => Math.Log(history[i].AdjustedClose / history[i-1].AdjustedClose)).ToArray();
            var ordered = returns.OrderBy(x => x).ToArray();
            var median = ordered[ordered.Length / 2];
            var dev = returns.Select(x => Math.Abs(x - median)).OrderBy(x => x).ToArray();
            var scale = Math.Max(1.4826 * dev[dev.Length / 2], 1e-4);
            bool shock = false;
            for (int i = currentIndex + 1; i <= lastIndex; i++)
            {
                var r = Math.Log(prices[i].AdjustedClose / prices[i-1].AdjustedClose);
                if (Math.Abs((r - median) / scale) >= cfg.ShockThreshold) { shock = true; break; }
            }
            var available = signals.Where(s => s.AvailableAt <= day &&
                s.AvailableAt >= day.AddDays(-cfg.PrecursorDays)).ToArray();
            var features = vocabulary.Select(v => Math.Min(10.0,
                available.Where(s => s.Feature == v).Select(s => s.DocumentId).Distinct(StringComparer.Ordinal).Count()) / 10.0).ToArray();
            result.Add(new ForwardSample($"{symbol}:{day:O}",symbol,day,day.AddDays(cfg.ForecastDays),
                features,shock,Math.Log(prices[lastIndex].AdjustedClose / current.AdjustedClose)));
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
