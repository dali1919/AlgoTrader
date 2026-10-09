using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public sealed record CapmResult(double Alpha, double Beta, double RSquared, double ExpectedAnnualReturn);
