namespace JointAdmission;

public static class AdmissionGuards
{
    public static void Validate(AdmissionPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var expectedId = policy.FundamentalProfile switch
        {
            AlgoTrader.Fundamental.Features.CorporateFeatureProfiles.Nine => "joint-reconstruction-admission-v1",
            AlgoTrader.Fundamental.Features.CorporateFeatureProfiles.Eight => "joint-reconstruction-admission-p8-v1",
            _ => throw new InvalidDataException("Unknown fundamental admission profile.")
        };
        if (policy.Id != expectedId || policy.TemporalMode != "HistoricalReconstruction"
            || policy.From > policy.Through || policy.Through >= DateOnly.FromDateTime(policy.EvidenceCutoff.UtcDateTime)
            || policy.Scopes.Length == 0 || policy.Scopes.Select(scope => scope.Symbol).Distinct().Count() != policy.Scopes.Length
            || policy.UnresolvedSymbols.Intersect(policy.Scopes.Select(scope => scope.Symbol)).Any())
        {
            throw new InvalidDataException("An explicit nonempty reconstruction scope with unique identities is required.");
        }
        var sources = new List<EvidenceSource> { policy.Calendar, policy.Fundamentals };
        foreach (var scope in policy.Scopes)
        {
            if (string.IsNullOrWhiteSpace(scope.Symbol) || string.IsNullOrWhiteSpace(scope.SecurityId)
                || scope.IssuerCik.Length != 10 || !scope.IssuerCik.All(char.IsAsciiDigit) || scope.IssuerCik.All(value => value == '0')
                || scope.PriceBasis != "SplitAdjustedOHLCNoDividends" || scope.IdentityReview != "ReviewedCommonShareContinuity"
                || scope.EventsReview != "ReviewedPriceReturnEvents" || scope.Primary.Length == 0 || scope.Documents.Length == 0
                || scope.Registry.Length == 0 || scope.ExcludedSessions.Distinct().Count() != scope.ExcludedSessions.Length
                || scope.ExcludedSessions.Any(day => day < policy.From || day > policy.Through))
            {
                throw new InvalidDataException("Unknown identity/events, missing primary sources and unreviewed price bases fail admission.");
            }
            sources.AddRange(scope.Primary);
            sources.Add(scope.Reference);
            sources.AddRange(scope.Documents);
        }
        if (sources.Any(source => string.IsNullOrWhiteSpace(source.Path) || source.Sha256.Length != 64
            || !source.Sha256.All(Uri.IsHexDigit) || source.ObservedAt > policy.EvidenceCutoff || source.ObservedAt < DateTimeOffset.UnixEpoch))
        {
            throw new InvalidDataException("Every source must be hash-bound and observed by the declared evidence cutoff.");
        }
    }

    public static void Compare(double primary, double reference)
    {
        if (!double.IsFinite(primary) || !double.IsFinite(reference) || primary <= 0 || reference <= 0
            || Math.Abs(primary - reference) > 0.01 + 0.0001 * Math.Abs(primary))
        {
            throw new InvalidDataException("Independent split-adjusted OHLC prices do not corroborate under the fixed tolerance.");
        }
    }
}
