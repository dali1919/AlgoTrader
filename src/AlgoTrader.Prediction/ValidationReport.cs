using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed record ValidationReport(double Brier, double BaselineBrier, double LogLoss, CalibrationBin[] Bins);
