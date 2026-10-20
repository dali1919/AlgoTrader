using Microsoft.ML.Data;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalTrendInput
{
    [VectorType(TechnicalMlDataset.FeatureCount)]
    public float[] Features { get; set; } = [];

    public uint Label
    {
        get; set;
    }
}
