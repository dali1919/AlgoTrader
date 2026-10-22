namespace AlgoTrader.Technical.ML;

internal sealed class StabilityPiController
{
    private readonly ControlledTrainingOptions _options;
    private double _integral;
    private double? _smoothedDrift;

    internal StabilityPiController(ControlledTrainingOptions options)
    {
        options.Validate();
        _options = options;
        _integral = options.InitialPenalty;
    }

    internal double Update(double drift)
    {
        if (!double.IsFinite(drift) || drift is < 0 or > 1)
        {
            throw new ArgumentException("A finite probability drift in [0, 1] is required.");
        }
        _smoothedDrift = _smoothedDrift.HasValue
            ? (1 - _options.Smoothing) * _smoothedDrift.Value + _options.Smoothing * drift : drift;
        var error = _smoothedDrift.Value / _options.Budget - 1;
        var proposedIntegral = Math.Clamp(_integral + _options.IntegralGain * error, 0, _options.MaximumPenalty);
        var proposed = _options.ProportionalGain * error + proposedIntegral;
        // Conditional integration: saturation cannot accumulate a hidden command.
        if (!(proposed > _options.MaximumPenalty && error > 0) && !(proposed < 0 && error < 0))
        {
            _integral = proposedIntegral;
        }
        return Math.Clamp(_options.ProportionalGain * error + _integral, 0, _options.MaximumPenalty);
    }
}
