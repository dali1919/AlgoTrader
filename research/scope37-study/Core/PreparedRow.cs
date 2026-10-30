namespace ScopeStudy;

public sealed record PreparedRow(string Symbol, string Segment, DateTimeOffset AsOf, float[] Technical,
    double[] Fundamental, string FundamentalProfile, string FundamentalSnapshotAtIntervalStart,
    string SourceSha256, DateTimeOffset? LabelEndAt, double? ForwardReturn,
    double? AssetNetReturn = null, double? BenchmarkReturn = null);
