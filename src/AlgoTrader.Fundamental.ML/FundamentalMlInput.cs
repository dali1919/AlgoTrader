using Microsoft.ML.Data;

namespace AlgoTrader.Fundamental.ML;

internal sealed class FundamentalMlInput
{
    [VectorType]
    public float[] Features { get; set; } = [];

    public uint Label
    {
        get; set;
    }
}
