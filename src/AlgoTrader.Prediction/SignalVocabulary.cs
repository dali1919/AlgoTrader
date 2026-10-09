using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record SignalVocabulary(int MinimumDocuments = 3, int MaximumFeatures = 64, int MaximumTermsPerDocument = 80);
