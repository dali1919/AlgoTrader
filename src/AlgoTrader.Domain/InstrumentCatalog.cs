namespace AlgoTrader.Domain;

public static class InstrumentCatalog
{
    public static void Validate(InstrumentCatalogSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.ReferenceSources is not null)
        {
            ReferenceSourceIntegrity.Validate(snapshot.ReferenceSources);
        }
        Require(ValidText(snapshot.Id, 128), "Invalid catalog version ID.");
        Require(snapshot.Instruments is { Length: > 0 and <= 500 }
            && snapshot.ResearchAssets is { Length: > 0 and <= 500 }
            && snapshot.ProviderMappings is { Length: > 0 and <= 5000 }
            && snapshot.Bindings is { Length: > 0 and <= 5000 }
            && snapshot.Memberships is { Length: > 0 and <= 5000 }, "Invalid catalog size.");
        Require(snapshot.Instruments.Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()
            == snapshot.Instruments.Length, "Duplicate instrument ID.");
        Require(snapshot.ResearchAssets.Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()
            == snapshot.ResearchAssets.Length, "Duplicate research asset ID.");

        foreach (var instrument in snapshot.Instruments)
        {
            Require(ValidText(instrument.Id, 128) && ValidText(instrument.Symbol, 64)
                && ValidText(instrument.Name, 500) && ValidText(instrument.Exchange, 64)
                && ValidText(instrument.AssetClass, 64) && ValidText(instrument.TradingCalendarId, 128)
                && instrument.Currency is { Length: 3 }
                && instrument.Currency.All(character => character is >= 'A' and <= 'Z'), "Invalid instrument metadata.");
            Require(instrument.TradableUntil is null || instrument.TradableFrom is not null
                && instrument.TradableUntil > instrument.TradableFrom, "Invalid instrument tradable lifetime.");
            try
            {
                _ = TimeZoneInfo.FindSystemTimeZoneById(instrument.TimeZoneId);
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            {
                throw new ArgumentException("Invalid instrument time zone.", nameof(snapshot), exception);
            }
        }

        Require(snapshot.ResearchAssets.All(asset => ValidText(asset.Id, 128) && ValidText(asset.Name, 500)),
            "Invalid research asset metadata.");
        var instruments = snapshot.Instruments.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var assets = snapshot.ResearchAssets.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var mapping in snapshot.ProviderMappings)
        {
            Require(instruments.Contains(mapping.InstrumentId) && ValidText(mapping.Provider, 64)
                && ValidText(mapping.ProviderSymbol, 64) && ValidPeriod(mapping.ValidFrom, mapping.ValidTo),
                "Invalid provider mapping or instrument reference.");
        }

        foreach (var binding in snapshot.Bindings)
        {
            Require(assets.Contains(binding.ResearchAssetId) && instruments.Contains(binding.InstrumentId)
                && ValidPeriod(binding.ValidFrom, binding.ValidTo)
                && (!binding.IsProxy || ValidText(binding.Rationale, 2000)), "Invalid research binding or proxy rationale.");
        }

        foreach (var membership in snapshot.Memberships)
        {
            Require(ValidText(membership.UniverseId, 128) && assets.Contains(membership.ResearchAssetId)
                && ValidPeriod(membership.ValidFrom, membership.ValidTo), "Invalid universe membership.");
        }

        NoOverlaps(snapshot.ProviderMappings.Select(item =>
            (item.Provider + "|" + item.InstrumentId, item.ValidFrom, item.ValidTo)));
        NoOverlaps(snapshot.ProviderMappings.Select(item =>
            (item.Provider + "|" + item.ProviderSymbol, item.ValidFrom, item.ValidTo)));
        NoOverlaps(snapshot.Bindings.Select(item => (item.ResearchAssetId, item.ValidFrom, item.ValidTo)));
        NoOverlaps(snapshot.Memberships.Select(item =>
            (item.UniverseId + "|" + item.ResearchAssetId, item.ValidFrom, item.ValidTo)));
    }

    public static ResolvedResearchInstrument Resolve(InstrumentCatalogSnapshot snapshot,
        string researchAssetId, string provider, DateOnly date, string universeId = "default")
    {
        Validate(snapshot);
        if (!snapshot.Memberships.Any(item => Equal(item.UniverseId, universeId)
            && Equal(item.ResearchAssetId, researchAssetId) && Includes(item.ValidFrom, item.ValidTo, date)))
        {
            throw new InvalidOperationException("Research asset is not a member of the requested universe at this date.");
        }

        var binding = snapshot.Bindings.SingleOrDefault(item => Equal(item.ResearchAssetId, researchAssetId)
            && Includes(item.ValidFrom, item.ValidTo, date))
            ?? throw new InvalidOperationException("No instrument binding exists at this date.");
        var mapping = snapshot.ProviderMappings.SingleOrDefault(item => Equal(item.InstrumentId, binding.InstrumentId)
            && Equal(item.Provider, provider) && Includes(item.ValidFrom, item.ValidTo, date))
            ?? throw new InvalidOperationException("No provider mapping exists at this date.");
        var instrument = snapshot.Instruments.Single(item => Equal(item.Id, binding.InstrumentId));
        if (!IsTradable(instrument, date))
        {
            throw new InvalidOperationException("Instrument is outside its declared tradable lifetime at this date.");
        }
        return new(researchAssetId, instrument, mapping.ProviderSymbol, binding.IsProxy, binding.Rationale, snapshot.Id);
    }

    public static InstrumentCatalogSnapshot Canonicalize(InstrumentCatalogSnapshot snapshot)
    {
        Validate(snapshot);
        return snapshot with
        {
            ReferenceSources = ReferenceSourceIntegrity.Canonicalize(snapshot.ReferenceSources),
            Instruments = snapshot.Instruments.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray(),
            ResearchAssets = snapshot.ResearchAssets.OrderBy(item => item.Id, StringComparer.Ordinal).ToArray(),
            ProviderMappings = snapshot.ProviderMappings.OrderBy(item => item.InstrumentId, StringComparer.Ordinal)
                .ThenBy(item => item.Provider, StringComparer.Ordinal).ThenBy(item => item.ValidFrom).ToArray(),
            Bindings = snapshot.Bindings.OrderBy(item => item.ResearchAssetId, StringComparer.Ordinal).ThenBy(item => item.ValidFrom).ToArray(),
            Memberships = snapshot.Memberships.OrderBy(item => item.UniverseId, StringComparer.Ordinal)
                .ThenBy(item => item.ResearchAssetId, StringComparer.Ordinal).ThenBy(item => item.ValidFrom).ToArray()
        };
    }

    // The end is exclusive, matching mapping and membership periods. Missing bounds retain legacy behavior.
    public static bool IsTradable(InstrumentDefinition instrument, DateOnly date) =>
        (instrument.TradableFrom is null || date >= instrument.TradableFrom)
        && (instrument.TradableUntil is null || date < instrument.TradableUntil);

    public static bool Includes(DateOnly from, DateOnly? to, DateOnly date) => from <= date && (to is null || date < to);

    private static bool ValidPeriod(DateOnly from, DateOnly? to) => to is null || to > from;

    private static bool ValidText(string? value, int maximumLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximumLength && value == value.Trim()
        && !value.Any(character => char.IsControl(character) || character == '|');

    private static bool Equal(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new ArgumentException(message);
        }
    }

    private static void NoOverlaps(IEnumerable<(string Key, DateOnly From, DateOnly? To)> periods)
    {
        foreach (var group in periods.GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = group.OrderBy(item => item.From).ToArray();
            Require(!ordered.Zip(ordered.Skip(1)).Any(pair => pair.First.To is null || pair.Second.From < pair.First.To),
                "Overlapping effective periods make the catalog ambiguous.");
        }
    }
}
