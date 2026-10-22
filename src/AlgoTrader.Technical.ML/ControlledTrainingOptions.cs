namespace AlgoTrader.Technical.ML;

public sealed record ControlledTrainingOptions(string Mode = "AdaptivePi", int Blocks = 20, int StepsPerBlock = 5,
    int WarmupBlocks = 2, double StepSize = .05, double L2 = .01, double FeatureClip = 10,
    double Budget = .0001, double FixedPenalty = .01, double InitialPenalty = .01,
    double ProportionalGain = .002, double IntegralGain = .001, double MaximumPenalty = .1,
    double Smoothing = .3)
{
    public void Validate()
    {
        double[] values = [StepSize,
            L2,
            FeatureClip,
            Budget,
            FixedPenalty,
            InitialPenalty,
            ProportionalGain,
            IntegralGain,
            MaximumPenalty,
            Smoothing];
        if (Mode is not ("Baseline" or "Fixed" or "AdaptivePi") || Blocks < 1 || StepsPerBlock < 1
            || WarmupBlocks < 0 || WarmupBlocks >= Blocks || values.Any(value => !double.IsFinite(value))
            || StepSize <= 0 || L2 < 0 || FeatureClip <= 0 || Budget is <= 0 or > 1
            || FixedPenalty < 0 || InitialPenalty < 0 || InitialPenalty > MaximumPenalty
            || ProportionalGain < 0 || IntegralGain < 0 || MaximumPenalty <= 0 || Smoothing is <= 0 or > 1)
        {
            throw new ArgumentException("Three explicit modes and finite bounded controller/training settings are required.");
        }
    }
}
