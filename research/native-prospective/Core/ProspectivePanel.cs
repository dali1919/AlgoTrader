using AlgoTrader.HostV6;

namespace NativeProspective;

public sealed record ProspectivePanel(DateOnly Session, DateTimeOffset ReceivedAt, NativeTechnicalPrediction[] Predictions,
    double[][] Frequency, double[][] Momentum);
