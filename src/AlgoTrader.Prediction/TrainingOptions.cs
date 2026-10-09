using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed record TrainingOptions(int Epochs = 350, double LearningRate = 0.04, double L2 = 0.01, int MinimumSamples = 30, int EmbargoDays = 7, double ValidationFraction = 0.2);
