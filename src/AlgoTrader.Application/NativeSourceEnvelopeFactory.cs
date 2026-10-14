using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public static class NativeSourceEnvelopeFactory
{
    public static NativeSourceEnvelope<NativeMacroVintage> Create(NativeMacroVintage source) =>
        new(source, new("macro", source.VersionId, Hash(source), source.AvailableAtUtc));
    public static NativeSourceEnvelope<NativeNewsEvent> Create(NativeNewsEvent source) =>
        new(source, new("news-event", source.VersionId, Hash(source), source.AvailableAtUtc));
    public static NativeSourceEnvelope<CorporateReportSource> Create(CorporateReportSource source) =>
        new(source, new("filing", source.Id, Hash(source), source.PublishedAtUtc));
    public static NativeSourceEnvelope<NativeMarketObservation> Create(NativeMarketObservation source) =>
        new(source, new("market", source.VersionId, source.ContentHash, source.AvailableAtUtc));

    private static string Hash<T>(T source) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(source))));
}
