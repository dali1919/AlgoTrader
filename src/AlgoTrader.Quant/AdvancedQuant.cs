namespace AlgoTrader.Quant;

public sealed record RiskReport(double HistoricalVaR, double HistoricalCVaR, double AnnualizedVolatility, double MaximumDrawdown, double Sharpe, int Observations);
public static class RiskAnalytics
{
    // Positive VaR/CVaR represent losses; empirical lower tail, no normality assumption.
    public static RiskReport Evaluate(IReadOnlyList<double> dailyReturns, double confidence=0.95, double annualRiskFree=0)
    {
        if(dailyReturns.Count<30 || confidence<=0 || confidence>=1 || dailyReturns.Any(x=>!double.IsFinite(x)||x<=-1))throw new ArgumentException("At least 30 finite daily returns > -100% required");
        var ordered=dailyReturns.OrderBy(x=>x).ToArray();
        var tailCount=Math.Max(1,(int)Math.Ceiling((1-confidence)*ordered.Length));
        var varLoss=Math.Max(0,-ordered[tailCount-1]);
        var cvar=Math.Max(0,-ordered.Take(tailCount).Average());
        double equity=1,peak=1,dd=0;
        foreach(var r in dailyReturns){equity*=1+r;peak=Math.Max(peak,equity);dd=Math.Max(dd,1-equity/peak);}
        return new(varLoss,cvar,Math.Sqrt(Statistics.Variance(dailyReturns)*252),dd,Statistics.Sharpe(dailyReturns,annualRiskFree/252),dailyReturns.Count);
    }
}

public sealed record FactorRegressionResult(double Intercept, double[] Betas, double RSquared, double ResidualStdDev, int Observations);
public static class FactorModel
{
    // OLS via Gaussian elimination with ridge penalty on slopes; intended for small factor sets.
    public static FactorRegressionResult Fit(double[] assetReturns, double[][] factors, double ridge=1e-8)
    {
        int n=assetReturns.Length,k=factors.Length;
        if(n<Math.Max(30,k+3)||k==0||factors.Any(x=>x.Length!=n)||assetReturns.Any(x=>!double.IsFinite(x))||factors.Any(x=>x.Any(v=>!double.IsFinite(v)))||ridge<0)throw new ArgumentException("Invalid factor matrix");
        int d=k+1;var a=new double[d,d+1];
        for(int t=0;t<n;t++)
        {
            var x=new double[d];x[0]=1;for(int j=0;j<k;j++)x[j+1]=factors[j][t];
            for(int i=0;i<d;i++){a[i,d]+=x[i]*assetReturns[t];for(int j=0;j<d;j++)a[i,j]+=x[i]*x[j];}
        }
        for(int j=1;j<d;j++)a[j,j]+=ridge;
        for(int p=0;p<d;p++)
        {
            int pivot=p;for(int r=p+1;r<d;r++)if(Math.Abs(a[r,p])>Math.Abs(a[pivot,p]))pivot=r;
            if(Math.Abs(a[pivot,p])<1e-14)throw new InvalidOperationException("Rank-deficient factors");
            for(int j=p;j<=d;j++)(a[p,j],a[pivot,j])=(a[pivot,j],a[p,j]);
            double scale=a[p,p];for(int j=p;j<=d;j++)a[p,j]/=scale;
            for(int i=0;i<d;i++)if(i!=p){double m=a[i,p];for(int j=p;j<=d;j++)a[i,j]-=m*a[p,j];}
        }
        var b=Enumerable.Range(0,d).Select(i=>a[i,d]).ToArray();
        double mean=assetReturns.Average(),sse=0,sst=0;
        for(int t=0;t<n;t++){double predicted=b[0];for(int j=0;j<k;j++)predicted+=b[j+1]*factors[j][t];sse+=Math.Pow(assetReturns[t]-predicted,2);sst+=Math.Pow(assetReturns[t]-mean,2);}
        return new(b[0],b.Skip(1).ToArray(),sst<1e-14?0:1-sse/sst,Math.Sqrt(sse/Math.Max(1,n-d)),n);
    }
}

public sealed record ScenarioResult(double ExpectedReturn,double Variance,double LossProbability,double[] ScenarioReturns);
public static class ScenarioAnalytics
{
    public static ScenarioResult Evaluate(double[] probabilities,double[][] assetReturns,double[] portfolioWeights)
    {
        if(probabilities.Length==0||probabilities.Length!=assetReturns.Length||portfolioWeights.Length==0||assetReturns.Any(x=>x.Length!=portfolioWeights.Length)||probabilities.Any(x=>x<0||!double.IsFinite(x))||Math.Abs(probabilities.Sum()-1)>1e-8||portfolioWeights.Any(x=>x<0||!double.IsFinite(x))||Math.Abs(portfolioWeights.Sum()-1)>1e-8)throw new ArgumentException("Invalid scenarios or weights");
        var r=assetReturns.Select(x=>x.Zip(portfolioWeights,(a,w)=>a*w).Sum()).ToArray();
        double mu=r.Zip(probabilities,(v,p)=>v*p).Sum();
        return new(mu,r.Zip(probabilities,(v,p)=>p*(v-mu)*(v-mu)).Sum(),r.Zip(probabilities,(v,p)=>v<0?p:0).Sum(),r);
    }
}

public sealed record WalkForwardFold(int TrainStart,int TrainEnd,int TestStart,int TestEnd);
public static class WalkForward
{
    public static IReadOnlyList<WalkForwardFold> Generate(int sampleCount,int trainingSize,int testSize,int embargo=0)
    {
        if(trainingSize<30||testSize<1||embargo<0||sampleCount<trainingSize+embargo+testSize)throw new ArgumentException("Insufficient data for walk-forward");
        var folds=new List<WalkForwardFold>();
        for(int start=0;start+trainingSize+embargo+testSize<=sampleCount;start+=testSize)
            folds.Add(new(start,start+trainingSize,start+trainingSize+embargo,start+trainingSize+embargo+testSize));
        return folds;
    }
}

public sealed record GarchForecast(double Omega,double Alpha,double Beta,double NextVariance);
public static class Garch11
{
    // Parameterized GARCH(1,1) forecast. Parameters must be estimated/calibrated out-of-sample.
    public static GarchForecast Forecast(IReadOnlyList<double> residuals,double omega,double alpha,double beta,double? lastVariance=null)
    {
        if(residuals.Count<30||residuals.Any(x=>!double.IsFinite(x))||omega<=0||alpha<0||beta<0||alpha+beta>=1)throw new ArgumentException("Invalid GARCH parameters or residuals");
        double variance=lastVariance??Statistics.Variance(residuals);
        if(variance<=0)throw new ArgumentException("Variance must be positive");
        return new(omega,alpha,beta,omega+alpha*Math.Pow(residuals[^1],2)+beta*variance);
    }
}
