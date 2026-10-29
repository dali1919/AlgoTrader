using AlgoTrader.HostV6;

namespace NativeProspective;

public sealed record ProspectiveOutcome(DateOnly Session, DateTimeOffset RecordedAt, NativeTechnicalInput[] Sources,
    double[] NetReturns, int[] Labels);
