namespace AlgoTrader.Macro.ML;

internal sealed class MacroMlNativeInput
{
    public float[] Features
    {
        get; set;
    } = [];
    public uint Label
    {
        get; set;
    }
    public float Weight
    {
        get; set;
    } = 1;
}
