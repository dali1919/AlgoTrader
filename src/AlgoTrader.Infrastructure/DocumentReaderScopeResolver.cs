using AlgoTrader.Application.Ports;

namespace AlgoTrader.Infrastructure;

public sealed class DocumentReaderScopeResolver(IReadOnlyDictionary<string, IDocumentContentReader> content,
    IReadOnlyDictionary<string, IDocumentManifestReader> manifests) : IDocumentReaderScopeResolver
{
    public IDocumentContentReader ResolveContent(string scope) => content.TryGetValue(scope, out var reader)
        ? reader : throw new ArgumentException("Unknown document scope");

    public IDocumentManifestReader ResolveManifest(string scope) => manifests.TryGetValue(scope, out var reader)
        ? reader : throw new ArgumentException("Unknown document scope");
}
