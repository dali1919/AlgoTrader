namespace NativeFundamental;

public sealed record CorporateObservation(string Symbol, DateTimeOffset AsOf, DateTimeOffset LabelEndAt, int Class,
    string Fold, string SnapshotId, string SourceSha256, string NativeModelId, Dictionary<string, string> ModelIds,
    double[] Technical, double[] TechnicalAvailability, double[] Corporate, double[] Combined,
    double[] Frequency, double[] Momentum);
