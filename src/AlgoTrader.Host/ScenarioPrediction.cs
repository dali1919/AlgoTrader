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

public sealed record ScenarioPrediction(string Symbol, string EventCategory, int HorizonBars, int SampleSize, double MeanAbnormalReturn, double MedianAbnormalReturn, double P05, double P95, double ProbabilityNegative, double BenchmarkAdjustedMean, double[] HistoricalAbnormalReturns, string[] EventIds, string Warning);
