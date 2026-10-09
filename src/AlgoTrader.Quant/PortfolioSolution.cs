using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public sealed record PortfolioSolution(double[] Weights, double ExpectedReturn, double Volatility, double Objective, int Iterations);
