namespace AlgoTrader.Quant;

public static class FactorModel
{
    // OLS via Gaussian elimination with ridge penalty on slopes; intended for small factor sets.
    public static FactorRegressionResult Fit(double[] assetReturns, double[][] factors, double ridge = 1e-8)
    {
        int n = assetReturns.Length, k = factors.Length;
        if (n < Math.Max(30, k + 3) || k == 0 || factors.Any(x => x.Length != n) || assetReturns.Any(x => !double.IsFinite(x)) || factors.Any(x => x.Any(v => !double.IsFinite(v))) || ridge < 0)
        {
            throw new ArgumentException("Invalid factor matrix");
        }

        int d = k + 1;
        var a = new double[d, d + 1];
        for (int t = 0; t < n; t++)
        {
            var x = new double[d];
            x[0] = 1;
            for (int j = 0; j < k; j++)
            {
                x[j + 1] = factors[j][t];
            }

            for (int i = 0; i < d; i++)
            {
                a[i, d] += x[i] * assetReturns[t];
                for (int j = 0; j < d; j++)
                {
                    a[i, j] += x[i] * x[j];
                }
            }
        }

        for (int j = 1; j < d; j++)
        {
            a[j, j] += ridge;
        }

        for (int p = 0; p < d; p++)
        {
            int pivot = p;
            for (int r = p + 1; r < d; r++)
            {
                if (Math.Abs(a[r, p]) > Math.Abs(a[pivot, p]))
                {
                    pivot = r;
                }
            }

            if (Math.Abs(a[pivot, p]) < 1e-14)
            {
                throw new InvalidOperationException("Rank-deficient factors");
            }

            for (int j = p; j <= d; j++)
            {
                (a[p, j], a[pivot, j]) = (a[pivot, j], a[p, j]);
            }

            double scale = a[p, p];
            for (int j = p; j <= d; j++)
            {
                a[p, j] /= scale;
            }

            for (int i = 0; i < d; i++)
            {
                if (i != p)
                {
                    double m = a[i, p];
                    for (int j = p; j <= d; j++)
                    {
                        a[i, j] -= m * a[p, j];
                    }
                }
            }
        }

        var b = Enumerable.Range(0, d).Select(i => a[i, d]).ToArray();
        double mean = assetReturns.Average(), sse = 0, sst = 0;
        for (int t = 0; t < n; t++)
        {
            double predicted = b[0];
            for (int j = 0; j < k; j++)
            {
                predicted += b[j + 1] * factors[j][t];
            }

            sse += Math.Pow(assetReturns[t] - predicted, 2);
            sst += Math.Pow(assetReturns[t] - mean, 2);
        }

        return new(b[0], b.Skip(1).ToArray(), sst < 1e-14 ? 0 : 1 - sse / sst, Math.Sqrt(sse / Math.Max(1, n - d)), n);
    }
}
