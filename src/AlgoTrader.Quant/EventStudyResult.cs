using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public sealed record EventStudyResult(double[] AbnormalReturns, double CumulativeAbnormalReturn, double MeanAbnormalReturn, double TStatistic);
