using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public enum FeatureSet
{
    MarketOnly,
    NewsOnly,
    Combined
}
