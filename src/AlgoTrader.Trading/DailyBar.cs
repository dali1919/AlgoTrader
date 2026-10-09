using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public sealed record DailyBar(DateTime Date, double Open, double High, double Low, double Close, double Volume);
