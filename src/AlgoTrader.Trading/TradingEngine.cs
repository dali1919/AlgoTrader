using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;
namespace AlgoTrader.Trading;
public sealed record DailyBar(DateTime Date,double Open,double High,double Low,double Close,double Volume);
public sealed record BacktestSettings(double InitialCapital=10000,double CommissionBps=5,double SlippageBps=5,double MaxPositionFraction=1.0);
public sealed record Trade(DateTime Date,string Side,double Quantity,double Price,double Fee,double CashAfter);
public sealed record BacktestReport(double FinalEquity,double TotalReturn,double AnnualizedReturn,double AnnualizedVolatility,double Sharpe,double MaxDrawdown,IReadOnlyList<double> EquityCurve,IReadOnlyList<Trade> Trades);
public interface IBarStrategy { double TargetAllocation(IReadOnlyList<DailyBar> history); }
public sealed class MovingAverageCross(int fast=20,int slow=50):IBarStrategy {
 public double TargetAllocation(IReadOnlyList<DailyBar> h){if(fast<=0||slow<=fast)throw new ArgumentException("fast must be < slow");if(h.Count<slow)return 0;double a=h.Skip(h.Count-fast).Average(x=>x.Close),b=h.Skip(h.Count-slow).Average(x=>x.Close);return a>b?1:0;}
}
public sealed class MomentumStrategy(int lookback=63,double threshold=0):IBarStrategy {
 public double TargetAllocation(IReadOnlyList<DailyBar> h){if(lookback<1)throw new ArgumentException("Invalid lookback");if(h.Count<=lookback)return 0;return h[^1].Close/h[^(lookback+1)].Close-1>threshold?1:0;}
}
public sealed class RiskLimits(double maxPositionFraction=0.5,double maxDrawdownStop=0.2){
 public double MaxPositionFraction{get;}=maxPositionFraction;
 public double MaxDrawdownStop{get;}=maxDrawdownStop;
 public double ClampTarget(double requested,double currentDrawdown){if(MaxPositionFraction<=0||MaxPositionFraction>1||MaxDrawdownStop<=0||MaxDrawdownStop>1)throw new ArgumentException("Invalid risk limits");return currentDrawdown>=MaxDrawdownStop?0:Math.Clamp(requested,0,MaxPositionFraction);}
}
public static class Backtester {
 // Signals are calculated using closes up to t-1, then executed at OPEN of t.
 // Mark equity at CLOSE of t. Long-only, fractional units, cash + one asset.
 public static BacktestReport Run(IReadOnlyList<DailyBar> bars,IBarStrategy strategy,BacktestSettings? settings=null,RiskLimits? risk=null){
  var s=settings??new();if(bars.Count<3||s.InitialCapital<=0||s.CommissionBps<0||s.SlippageBps<0||s.MaxPositionFraction<=0||s.MaxPositionFraction>1)throw new ArgumentException("Invalid backtest input");
  for(int i=0;i<bars.Count;i++){var b=bars[i];if(b.Open<=0||b.Close<=0||b.High<Math.Max(b.Open,b.Close)||b.Low>Math.Min(b.Open,b.Close)||(i>0&&b.Date<=bars[i-1].Date))throw new ArgumentException("Bars must be valid and chronological");}
  double cash=s.InitialCapital,qty=0,peak=s.InitialCapital;var eq=new List<double>{s.InitialCapital};var trades=new List<Trade>();double rate=(s.CommissionBps+s.SlippageBps)/10000;
  for(int t=1;t<bars.Count;t++){
   var bar=bars[t];var before=cash+qty*bar.Open;double drawdown=1-before/Math.Max(peak,before);double target=Math.Clamp(strategy.TargetAllocation(bars.Take(t).ToArray()),0,s.MaxPositionFraction);if(risk!=null)target=risk.ClampTarget(target,drawdown);
   double desired=target*before/bar.Open;double change=desired-qty;
   if(change>1e-10){double buy=Math.Min(change,Math.Max(0,cash)/(bar.Open*(1+rate)));if(buy>1e-10){double fee=buy*bar.Open*rate;cash-=buy*bar.Open+fee;qty+=buy;trades.Add(new(bar.Date,"BUY",buy,bar.Open,fee,cash));}}
   else if(change< -1e-10){double sell=Math.Min(qty,-change);double fee=sell*bar.Open*rate;cash+=sell*bar.Open-fee;qty-=sell;trades.Add(new(bar.Date,"SELL",sell,bar.Open,fee,cash));}
   var value=cash+qty*bar.Close;eq.Add(value);peak=Math.Max(peak,value);
  }
  var rets=Statistics.SimpleReturns(eq);var total=eq[^1]/s.InitialCapital-1;var ann=Math.Pow(eq[^1]/s.InitialCapital,252.0/(bars.Count-1))-1;var vol=Math.Sqrt(Statistics.Variance(rets)*252);return new(eq[^1],total,ann,vol,Statistics.Sharpe(rets),Statistics.MaxDrawdown(eq),eq,trades);
 }
}
