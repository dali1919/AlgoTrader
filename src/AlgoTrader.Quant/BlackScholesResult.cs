using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public sealed record BlackScholesResult(double Price, double Delta, double Gamma, double Vega, double ThetaAnnual, double Rho);
