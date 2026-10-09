using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public interface IPortfolioStrategy
{
    StrategyMetadata Metadata
    {
        get;
    }

    StrategyDecision Evaluate(StrategySnapshot snapshot);
}
