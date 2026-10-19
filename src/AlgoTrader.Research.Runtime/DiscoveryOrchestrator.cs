using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Prediction;
using AlgoTrader.MarketData;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.HostV6;

public sealed class DiscoveryOrchestrator(IResearchArchive archive, IDiscoveryRunStore runs, AlgoTrader.HostV6.DataHubOptions universe, IMarketBarRepository marketRepository, IReadOnlyList<MarketDataAsset> assets,
    InstrumentCatalogSnapshot? catalog = null, ITradingCalendarStore? calendarStore = null)
{
    public async Task<DiscoveryTrainResponse> RunFromStoredDataAsync(
        StoredDiscoveryTrainRequest request,
        CancellationToken cancellationToken)
    {
        if (request.From >= DateOnly.FromDateTime(request.Cutoff.UtcDateTime)
            || request.Cutoff > DateTimeOffset.UtcNow
            || request.Symbols.Length is < 1 or > 500
            || request.Symbols.Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.Symbols.Length)
        {
            throw new ArgumentException("Invalid stored-data validation window or symbol list.");
        }

        if (request.MarketTemporalMode is not ("StrictObservedAsOf" or "HistoricalReconstruction")
            || request.MarketKnownByUtc > DateTimeOffset.UtcNow
            || request.MarketTemporalMode == "StrictObservedAsOf" && request.MarketKnownByUtc is not null && request.MarketKnownByUtc != request.Cutoff)
        {
            throw new ArgumentException("Invalid market temporal mode or knowledge cutoff.");
        }
        var knownBy = request.MarketTemporalMode == "StrictObservedAsOf" ? request.Cutoff : request.MarketKnownByUtc ?? DateTimeOffset.UtcNow;

        var configured = assets.ToDictionary(asset => asset.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var symbol in request.Symbols.Where(symbol => !configured.ContainsKey(symbol)))
        {
            if (catalog is null)
            {
                throw new ArgumentException("All symbols must belong to the configured or dated historical universe.");
            }
            configured.Add(symbol, HistoricalMarketAssetResolver.Resolve(catalog, symbol, request.From,
                DateOnly.FromDateTime(request.Cutoff.UtcDateTime)));
        }

        if (request.RequireQualifiedReferences)
        {
            if (request.AllowIncompleteCoverage || catalog is null || calendarStore is null
                || request.Symbols.Any(symbol => configured[symbol].PriceReconciliation is null))
            {
                throw new InvalidDataException("Qualified research requires catalog/calendar sources, explicit reconciliation policies and complete coverage.");
            }
            ReferenceSourceIntegrity.RequireEligible(catalog.ReferenceSources, request.From,
                DateOnly.FromDateTime(request.Cutoff.UtcDateTime), request.Cutoff, knownBy);
        }
        var symbols = request.Symbols.Select(symbol => configured[symbol].Id).ToArray();
        var market = new List<MarketObservation>();
        var selectedRevisions = new List<NativeMarketObservation>();
        foreach (var symbol in symbols)
        {
            var revisions = await marketRepository.ReadNativeObservationsAsync(
                symbol,
                request.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                request.Cutoff,
                request.MarketTemporalMode,
                cancellationToken);
            var selected = StoredMarketRevisionSelector.Select(revisions, configured[symbol], request.Cutoff, knownBy, catalog);
            selectedRevisions.AddRange(selected);
            market.AddRange(selected.Select(bar => new MarketObservation(
                symbol,
                bar.AvailableAtUtc,
                bar.Close)));
        }

        if (selectedRevisions.Count == 0)
        {
            throw new InvalidOperationException("No market revisions were known within the requested window and knowledge cutoff.");
        }

        var boundaries = symbols.Select(symbol =>
        {
            var dates = market.Where(row => row.Symbol == symbol).Select(row => DateOnly.FromDateTime(row.At.UtcDateTime)).Order().ToArray();
            return new MarketBarCoverage(symbol, dates.Length == 0 ? null : dates[0], dates.Length == 0 ? null : dates[^1]);
        }).ToDictionary(boundary => boundary.Symbol, StringComparer.OrdinalIgnoreCase);
        var endDate = DateOnly.FromDateTime(request.Cutoff.UtcDateTime);
        var sessions = symbols.ToDictionary(symbol => symbol,
            symbol => market.Where(item => item.Symbol == symbol)
                .Select(item => DateOnly.FromDateTime(item.At.UtcDateTime)).ToHashSet(), StringComparer.OrdinalIgnoreCase);
        var references = new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase);
        var calendarSnapshots = new List<TradingCalendarSnapshot>();
        if (calendarStore is not null)
        {
            foreach (var calendarId in symbols.Select(symbol => configured[symbol].TradingCalendarId).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var snapshot = await calendarStore.GetCoveringAsync(calendarId, request.From, endDate, cancellationToken);
                if (snapshot is not null)
                {
                    TradingCalendarIntegrity.Validate(snapshot);
                    if (request.RequireQualifiedReferences || snapshot.ReferenceSources is not null)
                    {
                        ReferenceSourceIntegrity.RequireEligible(snapshot.ReferenceSources, request.From, endDate, request.Cutoff, knownBy);
                    }
                    references[calendarId] = snapshot.Days.Where(day => day.CloseUtc is not null && day.CloseUtc <= request.Cutoff
                        && day.Date >= request.From && day.Date <= endDate).Select(day => day.Date).ToHashSet();
                    calendarSnapshots.Add(snapshot);
                }
            }
        }
        var coverage = MarketCoverageEvaluator.Evaluate(
            symbols.Select(symbol => configured[symbol]).ToArray(),
            sessions,
            boundaries,
            request.From,
            endDate,
            references, catalog: catalog);
        if (!request.AllowIncompleteCoverage && coverage.Any(item => !item.IsComplete || !item.HasReferenceCalendar))
        {
            throw new InvalidOperationException(
                "Stored market data is incomplete or cannot be verified. Set AllowIncompleteCoverage only for exploratory runs.");
        }

        var reconciliationPolicies = symbols.Where(symbol => configured[symbol].PriceReconciliation is not null)
            .Order(StringComparer.Ordinal).ToDictionary(symbol => symbol, symbol => configured[symbol].PriceReconciliation!);
        return await RunAsync(
            new DiscoveryTrainRequest(market.ToArray(), request.Cutoff, request.Settings, request.MaximumDocuments),
            cancellationToken,
            coverage,
            calendarSnapshots.ToArray(),
            new StoredMarketInputSnapshot(request.MarketTemporalMode, knownBy, StoredMarketRevisionSelector.PolicyVersion,
                selectedRevisions.OrderBy(row => row.Symbol, StringComparer.Ordinal).ThenBy(row => row.AvailableAtUtc).ToArray(),
                symbols.Order(StringComparer.Ordinal).ToDictionary(symbol => symbol, symbol => configured[symbol].ProviderSymbols.Keys.ToArray()))
            {
                ReconciliationPolicies = reconciliationPolicies.Count == 0 ? null : reconciliationPolicies,
                ReferenceEligibilityPolicy = request.RequireQualifiedReferences ? ReferenceSourceIntegrity.PolicyVersion : null
            });
    }

    public async Task<DiscoveryTrainResponse> RunAsync(DiscoveryTrainRequest request, CancellationToken cancellationToken, MarketAssetCoverage[]? marketCoverage = null,
        TradingCalendarSnapshot[]? calendarSnapshots = null, StoredMarketInputSnapshot? marketInputSnapshot = null)
    {
        if (request.Cutoff > DateTimeOffset.UtcNow || request.MaximumDocuments is < 1 or > 10000 || request.Market.Length is < 1 or > 500000 || request.Market.Select(x => x.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).Count() > universe.MaxAssets)
        {
            throw new ArgumentException("Invalid cutoff, data size or asset count");
        }

        if (request.Settings is not null && request.Settings.MaxAssets > universe.MaxAssets)
        {
            throw new ArgumentException("LearningSettings.MaxAssets exceeds configured universe limit");
        }

        var effectiveSettings = request.Settings ?? new LearningSettings(MaxAssets: universe.MaxAssets);
        var catalogSnapshot = catalog is null ? null : InstrumentCatalog.Canonicalize(catalog);
        var dataset = await archive.ReadWindowAsync(request.Market.Min(x => x.At).AddDays(-effectiveSettings.PrecursorDays), request.Cutoff, request.MaximumDocuments, cancellationToken);
        var docs = dataset.Documents;
        var inputJson = JsonSerializer.Serialize(new
        {
            request.Cutoff,
            Settings = effectiveSettings,
            Market = request.Market.OrderBy(x => x.Symbol).ThenBy(x => x.At),
            MarketInputSnapshot = marketInputSnapshot,
            Documents = docs.OrderBy(x => x.Id),
            Catalog = catalogSnapshot,
            Calendars = calendarSnapshots?.OrderBy(snapshot => snapshot.Id, StringComparer.Ordinal).ToArray() ?? Array.Empty<TradingCalendarSnapshot>()
        });
        var inputHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(inputJson)));
        var clusters = SemanticEvidenceClustering.Cluster(docs, request.Cutoff);
        // Phase B uses only fold-local training and evidence available at each fold.
        var report = DiscoveryLearningPipeline.Run(request.Market, docs, request.Cutoff, effectiveSettings);
        var runId = Guid.NewGuid().ToString("N");
        await runs.SaveAsync(runId, request.Cutoff, JsonSerializer.Serialize(new
        {
            Report = report,
            InputHash = inputHash,
            Settings = effectiveSettings,
            Coverage = dataset.Coverage,
            MarketCoverage = marketCoverage,
            MarketTemporalMode = marketInputSnapshot?.TemporalMode ?? "CallerSupplied",
            CatalogVersionId = catalogSnapshot?.Id,
            CalendarVersionIds = calendarSnapshots?.Select(snapshot => snapshot.Id).Order(StringComparer.Ordinal).ToArray() ?? [],
            Inputs = JsonSerializer.Deserialize<JsonElement>(inputJson)
        }), cancellationToken);

        var warnings = new[] { "Corroboration means multiple publisher labels, not factual verification.", "Historical GDELT metadata is not original article text; snapshot timestamps are conservative.", "Model quality and trading profitability require independent real-data validation.", dataset.Coverage.Truncated ? "Document cap reached: stratified monthly sample; not complete coverage." : "All eligible documents in the requested window selected." }
            .Concat(new[] { "Market temporal mode: " + (marketInputSnapshot?.TemporalMode ?? "CallerSupplied") + "; this describes market inputs, not a universal observed-as-of proof for documents or calendars." })
            .Concat(marketCoverage?.SelectMany(item => item.Warnings).Distinct(StringComparer.Ordinal) ?? Enumerable.Empty<string>())
            .ToArray();
        return new(runId, docs.Length, clusters.Length, clusters.Count(c => c.Corroborated), report.PhaseA.Discovery.Shocks.Length, report.PhaseB.Length, report.Validation, warnings, dataset.Coverage, inputHash, marketCoverage,
            marketInputSnapshot?.TemporalMode ?? "CallerSupplied");
    }

    public async Task<string?> GetReportAsync(string id, CancellationToken cancellationToken)
    {
        if (id.Length != 32 || !id.All(Uri.IsHexDigit))
        {
            return null;
        }

        return await runs.ReadAsync(id, cancellationToken);
    }
}
