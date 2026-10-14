using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Prediction;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

public sealed record DiscoveryTrainResponse(string RunId, int Documents, int Clusters, int CorroboratedClusters, int PhaseAShocks, int PhaseBPredictions, WalkForwardSummary Validation, string[] Warnings, ArchiveCoverage? Coverage = null, string? InputHash = null, MarketAssetCoverage[]? MarketCoverage = null, string MarketTemporalMode = "CallerSupplied");
