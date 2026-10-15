using AlgoTrader.Domain;

namespace AlgoTrader.Persistence;

public sealed class SelectedAnalysisInputVerifier(
    IReadOnlyDictionary<string, IAnalysisInputVerifier> nativeVerifiers,
    IReadOnlyList<DocumentVerificationScope> documents) : IAnalysisInputVerifier
{
    public async Task VerifyAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        context = AnalysisContractIntegrity.Canonicalize(context);
        var groups = new Dictionary<IAnalysisInputVerifier, HashSet<AnalysisDataReference>>(ReferenceEqualityComparer.Instance);
        foreach (var input in context.Inputs)
        {
            if (input.Family != "document")
            {
                if (!nativeVerifiers.TryGetValue(input.Family, out var verifier))
                {
                    throw new ArgumentException("Unsupported verified source family.");
                }
                Add(groups, verifier, input);
                continue;
            }
            AnalysisDocumentSource? found = null;
            foreach (var scope in documents)
            {
                AnalysisDocumentSource source;
                try
                {
                    source = await scope.Sources.GetDocumentAsync(input.VersionId, cancellationToken);
                }
                catch (KeyNotFoundException)
                {
                    continue;
                }
                if (found is not null && found != source)
                {
                    throw new InvalidDataException("Document ID has conflicting specialist metadata.");
                }
                found = source;
                Add(groups, scope.Verifier, input);
            }
            if (found is null)
            {
                throw new ArgumentException("Document input requires an exact retained version.");
            }
        }
        foreach (var group in groups)
        {
            // Keep each owner's full provenance/temporal verification and batch proof cache.
            await group.Key.VerifyAsync(context with
            {
                Inputs = group.Value.ToArray()
            }, cancellationToken);
        }
    }

    private static void Add(Dictionary<IAnalysisInputVerifier, HashSet<AnalysisDataReference>> groups,
        IAnalysisInputVerifier verifier, AnalysisDataReference input)
    {
        if (!groups.TryGetValue(verifier, out var inputs))
        {
            inputs = [];
            groups.Add(verifier, inputs);
        }
        inputs.Add(input);
    }
}
