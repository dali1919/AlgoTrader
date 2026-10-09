using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record DiscoveryTrainRequest(MarketObservation[] Market, DateTimeOffset Cutoff, LearningSettings? Settings = null, int MaximumDocuments = 10000);
