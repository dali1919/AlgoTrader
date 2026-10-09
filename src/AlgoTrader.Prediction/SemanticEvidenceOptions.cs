using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AlgoTrader.Prediction;

public sealed record SemanticEvidenceOptions(int Dimensions = 256, double SimilarityThreshold = 0.73, int MinimumIndependentPublishers = 2, int MaximumDocuments = 10000);
