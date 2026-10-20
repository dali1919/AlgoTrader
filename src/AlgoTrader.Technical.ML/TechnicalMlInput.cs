using Microsoft.ML.Data;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalMlInput
{
    [VectorType(TechnicalMlDataset.FeatureCount)]
    public float[] Features { get; set; } = [];

    public bool Label
    {
        get; set;
    }
}
