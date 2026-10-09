using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public sealed class RiskLimits(double maxPositionFraction = 0.5, double maxDrawdownStop = 0.2)
{
    public double MaxPositionFraction { get; } = maxPositionFraction;
    public double MaxDrawdownStop { get; } = maxDrawdownStop;

    public double ClampTarget(double requested, double currentDrawdown)
    {
        if (MaxPositionFraction <= 0 || MaxPositionFraction > 1 || MaxDrawdownStop <= 0 || MaxDrawdownStop > 1)
        {
            throw new ArgumentException("Invalid risk limits");
        }

        return currentDrawdown >= MaxDrawdownStop ? 0 : Math.Clamp(requested, 0, MaxPositionFraction);
    }
}
