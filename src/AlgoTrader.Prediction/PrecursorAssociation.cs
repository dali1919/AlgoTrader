using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record PrecursorAssociation(string Feature, int ExposedWindows, int ExposedShocks, int UnexposedWindows, int UnexposedShocks, double ExposedRate, double BaselineRate, double SmoothedRiskRatio);
