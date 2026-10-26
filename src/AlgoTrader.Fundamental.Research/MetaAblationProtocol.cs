namespace AlgoTrader.Fundamental.Research;

public sealed record MetaAblationProtocol(MetaAblationCandidate[] Candidates, double SelectionFraction = .2,
    double[]? ReferenceBlendAlphas = null)
{
    public double[] BlendAlphas => ReferenceBlendAlphas ?? [.25, .5, .75, 1];

    public void Validate()
    {
        if (Candidates is null || Candidates.Length is < 1 or > 32 || Candidates.Any(candidate => candidate is null
            || string.IsNullOrWhiteSpace(candidate.Name) || candidate.Name.Length > 80
            || new[] { "Uniform", "FittingPrior", "NativeTrainingPrior", "Selected", "OriginalTF", "OriginalTFM", "Technical", "Fundamental", "Macro" }.Contains(candidate.Name)
            || candidate.Name.StartsWith("Pool-", StringComparison.Ordinal) || candidate.Name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')
            || candidate.Options is null) || Candidates.Select(candidate => candidate.Name).Distinct().Count() != Candidates.Length
            || !double.IsFinite(SelectionFraction) || SelectionFraction is < .1 or > .4
            || BlendAlphas.Length == 0 || BlendAlphas.Distinct().Count() != BlendAlphas.Length
            || BlendAlphas.Any(value => !double.IsFinite(value) || value is < 0 or > 1))
        {
            throw new ArgumentException("A bounded frozen candidate grid and independent chronological selection are required.");
        }
        foreach (var candidate in Candidates)
        {
            candidate.Options.Validate();
        }
    }
}
