namespace NativeFundamental;

public sealed record AugmentedRow(string Symbol, DateTimeOffset AsOf, DateTimeOffset LabelEndAt, int Class,
    float[] Features, string FeatureId);
