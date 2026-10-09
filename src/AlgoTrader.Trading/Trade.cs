using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public sealed record Trade(DateTime Date, string Side, double Quantity, double Price, double Fee, double CashAfter);
