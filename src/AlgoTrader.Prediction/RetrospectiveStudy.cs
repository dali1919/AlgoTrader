using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record RetrospectiveStudy(DiscoveryReport Discovery, ResearchCase[] Cases, ResearchSignal[] Signals, string[] SelectedFeatures, string[] Warnings);
