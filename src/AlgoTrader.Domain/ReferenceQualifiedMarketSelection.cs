namespace AlgoTrader.Domain;

public sealed record ReferenceQualifiedMarketSelection(string PolicyVersion, string ReferenceSnapshotSha256,
    NativeMarketObservation[] Observations);
