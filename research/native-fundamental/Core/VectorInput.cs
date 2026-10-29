using Microsoft.ML.Data;

namespace NativeFundamental;

public sealed class VectorInput
{
    [VectorType]
    public float[] Features { get; set; } = [];

    public uint Label { get; set; }
}
