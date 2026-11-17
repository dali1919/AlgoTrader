using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Technical.ML;
using AlgoTrader.Fundamental.Features;
using ScopeStudy;

namespace JointAdmission;

public static class AdmissionExport
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public static object Run(string policyPath, string expectedPolicySha256, string output)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(policyPath))!;
        var rawPolicy = BoundEvidence.Read(root, new(Path.GetFileName(policyPath), expectedPolicySha256, DateTimeOffset.UtcNow, []));
        var policy = JsonSerializer.Deserialize<AdmissionPolicy>(rawPolicy, Json) ?? throw new InvalidDataException("Missing reviewed policy.");
        AdmissionGuards.Validate(policy);
        if (policy.EvidenceCutoff > DateTimeOffset.UtcNow || Directory.Exists(output))
        {
            throw new InvalidDataException("The evidence cutoff cannot be future-dated and output must be new.");
        }
        using var calendarDocument = JsonDocument.Parse(BoundEvidence.Read(root, policy.Calendar));
        var calendar = new Dictionary<DateOnly, DateTimeOffset>();
        foreach (var item in calendarDocument.RootElement.EnumerateArray())
        {
            var day = DateOnly.Parse(item.GetProperty("session").GetString()!);
            var close = DateTimeOffset.Parse(item.GetProperty("close").GetString()!);
            if (close.Offset != TimeSpan.Zero || DateOnly.FromDateTime(close.UtcDateTime) != day
                || calendar.Count > 0 && day <= calendar.Keys.Last() || !calendar.TryAdd(day, close))
            {
                throw new InvalidDataException("The original calendar must be unique, ordered and UTC-close-bound.");
            }
        }
        var fundamentalBytes = BoundEvidence.Read(root, policy.Fundamentals);
        var rowsByHorizon = new Dictionary<int, List<PreparedRow>> { [63] = [], [252] = [] };
        var inventory = new List<object>();
        foreach (var scope in policy.Scopes)
        {
            foreach (var document in scope.Documents)
            {
                BoundEvidence.Read(root, document);
            }
            var fundamentals = FundamentalIntervals.Read(fundamentalBytes, scope.Symbol, calendar.Keys.ToArray(), policy.FundamentalProfile);
            var segments = MarketEvidence.Read(root, scope, policy, calendar);
            foreach (var horizon in rowsByHorizon.Keys)
            {
                var target = StudyTarget.Resolve(horizon == 63 ? "Medium" : "Long");
                var missingFundamentals = 0;
                var all = new List<PreparedRow>();
                foreach (var segment in segments)
                {
                    foreach (var technical in TechnicalMlDataset.Build(segment, target.ReturnProtocol))
                    {
                        var day = DateOnly.FromDateTime(technical.AsOf.UtcDateTime);
                        if (!fundamentals.TryGetValue(day, out var fundamental))
                        {
                            missingFundamentals++;
                            continue;
                        }
                        var snapshot = fundamental.GetProperty("snapshotAtStart").GetString()!;
                        var sourceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                            expectedPolicySha256 + "|" + technical.SourceSha256 + "|" + snapshot)));
                        all.Add(new(scope.Symbol, scope.SecurityId + ":" + segment.Bars[0].Session,
                            technical.AsOf, technical.Features, FundamentalIntervals.SelectedValues(fundamental, policy.FundamentalProfile).Select(value => value.GetDouble()).ToArray(),
                            policy.FundamentalProfile, snapshot, sourceHash, technical.LabelEndAt, technical.ForwardReturn,
                            technical.AssetNetReturn, null,
                            policy.FundamentalProfile == CorporateFeatureProfiles.Nine ? fundamental.GetProperty("debtQualificationPolicy").GetString() : null,
                            policy.FundamentalProfile == CorporateFeatureProfiles.Nine ? fundamental.GetProperty("debtQualificationSha256").GetString() : null));
                    }
                }
                if (all.Count == 0)
                {
                    throw new InvalidDataException("An empty cohort cannot satisfy joint admission.");
                }
                StudyAdmission.Validate(all.ToArray());
                StudyTarget.ValidateRows(target, all.ToArray());
                if (all.Any(row => row.LabelEndAt.HasValue && row.LabelEndAt.Value > calendar[policy.Through]))
                {
                    throw new InvalidDataException("Labels must mature by the retained final session close.");
                }
                rowsByHorizon[horizon].AddRange(all);
                inventory.Add(new { scope.Symbol, HorizonSessions = horizon, PriceBars = segments.Sum(segment => segment.Bars.Length),
                    JointObservations = all.Count, MatureLabels = all.Count(row => row.LabelEndAt.HasValue),
                    UnmaturedLabels = all.Count(row => !row.LabelEndAt.HasValue), MissingFundamentals = missingFundamentals,
                    FirstDecision = all[0].AsOf, LastDecision = all[^1].AsOf });
            }
        }
        Directory.CreateDirectory(output);
        var files = new Dictionary<string, string>();
        foreach (var pair in rowsByHorizon)
        {
            foreach (var mature in new[] { true, false })
            {
                var name = (mature ? "training-" : "inference-") + pair.Key + ".jsonl";
                var rows = pair.Value.Where(row => row.LabelEndAt.HasValue == mature).OrderBy(row => row.AsOf).ThenBy(row => row.Symbol).ToArray();
                var path = Path.Combine(output, name);
                using (var stream = new FileStream(path, FileMode.CreateNew))
                using (var writer = new StreamWriter(stream))
                {
                    foreach (var row in rows)
                    {
                        writer.WriteLine(JsonSerializer.Serialize(row));
                    }
                }
                files[name] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            }
        }
        var report = new { PolicyId = policy.Id, PolicySha256 = expectedPolicySha256, policy.TemporalMode, policy.From, policy.Through,
            policy.EvidenceCutoff, ScopeAdmission = "AdmittedForDeclaredResearchReconstruction", Inventory = inventory, Files = files,
            Targets = new[] { "Medium", "Long" }.Select(StudyTarget.Resolve).Select(target => new { target.Name, target.HorizonSessions,
                target.TargetId, target.Boundaries, target.BoundaryRule, target.RoundTripCostBps }).ToArray(),
            policy.UnresolvedSymbols, PriceBasis = "SplitAdjustedOHLCNoDividends", RoundTripCostBps = 20,
            FundamentalProfile = policy.FundamentalProfile, FundamentalFeatureNames = CorporateFeatureProfiles.Names(policy.FundamentalProfile),
            PredictiveValidation = "NotEstablished", ProductionRelease = false, NativeRawCloseCertificateExpanded = false };
        using var reportStream = new FileStream(Path.Combine(output, "admission.json"), FileMode.CreateNew);
        JsonSerializer.Serialize(reportStream, report, new JsonSerializerOptions { WriteIndented = true });
        return report;
    }
}
