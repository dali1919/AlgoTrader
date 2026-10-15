namespace AlgoTrader.Application.Ports;

public interface IDocumentReaderScopeResolver
{
    IDocumentContentReader ResolveContent(string scope);
    IDocumentManifestReader ResolveManifest(string scope);
}
