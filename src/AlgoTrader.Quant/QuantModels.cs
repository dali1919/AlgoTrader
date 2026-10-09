using System;
using System.Collections.Generic;
using System.Linq;
namespace AlgoTrader.Quant;

public static class Statistics {
 public static double Mean(IEnumerable<double> x) { var a=x.ToArray(); if(a.Length==0)throw new ArgumentException("Empty series"); return a.Average(); }
 public static double Variance(IReadOnlyList<double> x) { if(x.Count<2)throw new ArgumentException("At least two samples required");var m=x.Average();return x.Sum(v=>(v-m)*(v-m))/(x.Count-1); }
 public static double Covariance(IReadOnlyList<double> x,IReadOnlyList<double> y){if(x.Count!=y.Count||x.Count<2)throw new ArgumentException("Series must be aligned and have >=2 samples");double a=x.Average(),b=y.Average();return Enumerable.Range(0,x.Count).Sum(i=>(x[i]-a)*(y[i]-b))/(x.Count-1);}
 public static double[,] CovarianceMatrix(double[][] returns,double ridge=1e-8){if(returns.Length==0||returns.Any(r=>r.Length!=returns[0].Length))throw new ArgumentException("Aligned assets required");int n=returns.Length;var c=new double[n,n];for(int i=0;i<n;i++)for(int j=0;j<n;j++)c[i,j]=Covariance(returns[i],returns[j])+(i==j?ridge:0);return c;}
 public static double[] SimpleReturns(IReadOnlyList<double> prices){if(prices.Count<2||prices.Any(p=>p<=0||!double.IsFinite(p)))throw new ArgumentException("Positive prices required");return Enumerable.Range(1,prices.Count-1).Select(i=>prices[i]/prices[i-1]-1).ToArray();}
 public static double MaxDrawdown(IReadOnlyList<double> equity){double peak=double.NegativeInfinity,dd=0;foreach(var v in equity){if(v<=0)throw new ArgumentException("Positive equity required");peak=Math.Max(peak,v);dd=Math.Max(dd,1-v/peak);}return dd;}
 public static double Sharpe(IReadOnlyList<double> periodReturns,double riskFreePerPeriod=0,int periodsPerYear=252){if(periodReturns.Count<2)return 0;var excess=periodReturns.Select(r=>r-riskFreePerPeriod).ToArray();var std=Math.Sqrt(Variance(excess));return std<1e-14?0:Math.Sqrt(periodsPerYear)*excess.Average()/std;}
}

public sealed record CapmResult(double Alpha,double Beta,double RSquared,double ExpectedAnnualReturn);
public static class Capm {
 public static CapmResult Fit(IReadOnlyList<double> assetReturns,IReadOnlyList<double> marketReturns,double annualRiskFreeRate,int periodsPerYear=252){
  if(periodsPerYear<=0)throw new ArgumentOutOfRangeException(nameof(periodsPerYear));var varM=Statistics.Variance(marketReturns);if(varM<1e-18)throw new ArgumentException("Market variance is zero");var beta=Statistics.Covariance(assetReturns,marketReturns)/varM;var alpha=assetReturns.Average()-beta*marketReturns.Average();var varA=Statistics.Variance(assetReturns);var r2=varA<1e-18?0:Math.Clamp(beta*beta*varM/varA,0,1);var marketAnnual=marketReturns.Average()*periodsPerYear;return new(alpha,beta,r2,annualRiskFreeRate+beta*(marketAnnual-annualRiskFreeRate));
 }
}

public sealed record BlackScholesResult(double Price,double Delta,double Gamma,double Vega,double ThetaAnnual,double Rho);
public static class BlackScholes {
 static double Pdf(double x)=>Math.Exp(-0.5*x*x)/Math.Sqrt(2*Math.PI);
 // Abramowitz-Stegun approximation; max absolute CDF error ~7.5e-8.
 public static double Cdf(double x){double z=Math.Abs(x),t=1/(1+0.2316419*z);double p=1-Pdf(z)*t*(0.319381530+t*(-0.356563782+t*(1.781477937+t*(-1.821255978+t*1.330274429))));return x>=0?p:1-p;}
 public static BlackScholesResult Evaluate(bool isCall,double spot,double strike,double years,double rate,double volatility,double dividendYield=0){
  if(spot<=0||strike<=0||years<=0||volatility<=0||!double.IsFinite(spot+strike+years+rate+volatility+dividendYield))throw new ArgumentException("Invalid option parameters");
  var sq=Math.Sqrt(years);var d1=(Math.Log(spot/strike)+(rate-dividendYield+0.5*volatility*volatility)*years)/(volatility*sq);var d2=d1-volatility*sq;var q=Math.Exp(-dividendYield*years);var r=Math.Exp(-rate*years);var phi=Pdf(d1);
  double price,delta,theta,rho;
  if(isCall){price=spot*q*Cdf(d1)-strike*r*Cdf(d2);delta=q*Cdf(d1);theta=-spot*q*phi*volatility/(2*sq)+dividendYield*spot*q*Cdf(d1)-rate*strike*r*Cdf(d2);rho=strike*years*r*Cdf(d2);}
  else{price=strike*r*Cdf(-d2)-spot*q*Cdf(-d1);delta=q*(Cdf(d1)-1);theta=-spot*q*phi*volatility/(2*sq)-dividendYield*spot*q*Cdf(-d1)+rate*strike*r*Cdf(-d2);rho=-strike*years*r*Cdf(-d2);}
  return new(price,delta,q*phi/(spot*volatility*sq),spot*q*phi*sq,theta,rho);
 }
 public static double ImpliedVolatility(bool isCall,double marketPrice,double spot,double strike,double years,double rate,double dividendYield=0){
  if(years<=0||spot<=0||strike<=0)throw new ArgumentException("Invalid contract");double q=Math.Exp(-dividendYield*years),r=Math.Exp(-rate*years);double intrinsic=Math.Max(0,isCall?spot*q-strike*r:strike*r-spot*q),upper=isCall?spot*q:strike*r;
  if(marketPrice<intrinsic-1e-8||marketPrice>=upper)throw new ArgumentOutOfRangeException(nameof(marketPrice),"Outside arbitrage bounds");
  double lo=1e-6,hi=5;for(int i=0;i<110;i++){double mid=(lo+hi)/2;var p=Evaluate(isCall,spot,strike,years,rate,mid,dividendYield).Price;if(p<marketPrice)lo=mid;else hi=mid;}return (lo+hi)/2;
 }
}

public sealed record PortfolioSolution(double[] Weights,double ExpectedReturn,double Volatility,double Objective,int Iterations);
public static class Markowitz {
 // Long-only mean-variance optimization using projected gradient on the probability simplex.
 public static PortfolioSolution Optimize(double[] annualExpectedReturns,double[,] annualCovariance,double riskAversion=3,int iterations=12000,double tolerance=1e-11){
  int n=annualExpectedReturns.Length;if(n==0||annualCovariance.GetLength(0)!=n||annualCovariance.GetLength(1)!=n||riskAversion<=0)throw new ArgumentException("Invalid optimization input");
  if(annualExpectedReturns.Any(x=>!double.IsFinite(x)))throw new ArgumentException("Non-finite return");
  for(int i=0;i<n;i++)for(int j=0;j<n;j++)if(!double.IsFinite(annualCovariance[i,j])||Math.Abs(annualCovariance[i,j]-annualCovariance[j,i])>1e-7)throw new ArgumentException("Covariance must be finite and symmetric");
  var w=Enumerable.Repeat(1.0/n,n).ToArray();double maxRow=0;for(int i=0;i<n;i++){double sum=0;for(int j=0;j<n;j++)sum+=Math.Abs(annualCovariance[i,j]);maxRow=Math.Max(maxRow,sum);}double step=1/(riskAversion*Math.Max(maxRow,1e-8));int iter=0;
  for(;iter<iterations;iter++){var gradient=new double[n];for(int i=0;i<n;i++){gradient[i]=-annualExpectedReturns[i];for(int j=0;j<n;j++)gradient[i]+=riskAversion*annualCovariance[i,j]*w[j];}var next=ProjectSimplex(Enumerable.Range(0,n).Select(i=>w[i]-step*gradient[i]).ToArray());var diff=Enumerable.Range(0,n).Sum(i=>Math.Abs(next[i]-w[i]));w=next;if(diff<tolerance)break;}
  double ret=0,var=0;for(int i=0;i<n;i++){ret+=w[i]*annualExpectedReturns[i];for(int j=0;j<n;j++)var+=w[i]*annualCovariance[i,j]*w[j];}return new(w,ret,Math.Sqrt(Math.Max(0,var)),ret-riskAversion*var/2,iter);
 }
 public static double[] ProjectSimplex(double[] v){var sorted=v.OrderByDescending(x=>x).ToArray();double sum=0,theta=0;int rho=0;for(int i=0;i<sorted.Length;i++){sum+=sorted[i];var t=(sum-1)/(i+1);if(sorted[i]>t){rho=i+1;theta=t;}}if(rho==0)throw new ArgumentException("Empty simplex");return v.Select(x=>Math.Max(0,x-theta)).ToArray();}
 public static PortfolioSolution OptimizeFromDailyReturns(double[][] returns,double annualRiskAversion=3){var mu=returns.Select(r=>r.Average()*252).ToArray();var cov=Statistics.CovarianceMatrix(returns);for(int i=0;i<mu.Length;i++)for(int j=0;j<mu.Length;j++)cov[i,j]*=252;return Optimize(mu,cov,annualRiskAversion);}
}

public sealed record EventStudyResult(double[] AbnormalReturns,double CumulativeAbnormalReturn,double MeanAbnormalReturn,double TStatistic);
public static class EventStudy {
 public static EventStudyResult Evaluate(IReadOnlyList<double> asset,IReadOnlyList<double> benchmark,double alpha=0,double beta=1){if(asset.Count!=benchmark.Count||asset.Count<2)throw new ArgumentException("Aligned event windows required");var a=Enumerable.Range(0,asset.Count).Select(i=>asset[i]-(alpha+beta*benchmark[i])).ToArray();double sd=Math.Sqrt(Statistics.Variance(a));return new(a,a.Sum(),a.Average(),sd<1e-14?0:a.Average()/(sd/Math.Sqrt(a.Length)));}
}
