namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlCalibrationDiagnostics(int Epochs, double GradientNorm, bool Converged);
