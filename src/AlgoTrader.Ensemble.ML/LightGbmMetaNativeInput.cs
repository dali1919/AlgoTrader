using Microsoft.ML.Data;

namespace AlgoTrader.Ensemble.ML;

internal sealed class LightGbmMetaNativeInput
{
    [VectorType]
    public float[] Features { get; set; } = [];
    public uint Label
    {
        get; set;
    }
    public float Weight { get; set; } = 1;
}
