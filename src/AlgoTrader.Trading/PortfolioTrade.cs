using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record PortfolioTrade(DateTime Date, string Symbol, string Side, double Quantity, double Price, double Cost);
