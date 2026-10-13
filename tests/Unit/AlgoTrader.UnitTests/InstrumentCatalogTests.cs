using AlgoTrader.Domain;

namespace AlgoTrader.UnitTests;

public sealed class InstrumentCatalogTests
{
    private static readonly DateOnly Start = new(2020, 1, 1);
    private static readonly DateOnly SwitchDate = new(2025, 1, 1);

    [Test]
    public void Resolve_RenamedProviderSymbolUsesExclusiveEndBoundaryAndStableInstrumentIdentity()
    {
        var snapshot = Snapshot() with
        {
            ProviderMappings =
            [
                new("instrument-1", "Provider", "OLD", Start, SwitchDate),
                new("instrument-1", "Provider", "NEW", SwitchDate)
            ]
        };

        var before = InstrumentCatalog.Resolve(snapshot, "INDEX", "provider", SwitchDate.AddDays(-1));
        var boundary = InstrumentCatalog.Resolve(snapshot, "INDEX", "PROVIDER", SwitchDate);

        Assert.That(before.ProviderSymbol, Is.EqualTo("OLD"));
        Assert.That(boundary.ProviderSymbol, Is.EqualTo("NEW"));
        Assert.That(before.Instrument.Id, Is.EqualTo(boundary.Instrument.Id));
        Assert.That(boundary.IsProxy, Is.True);
        Assert.That(boundary.Rationale, Is.EqualTo("Research approximation"));
        Assert.That(boundary.CatalogVersionId, Is.EqualTo(snapshot.Id));
    }

    [Test]
    public void Resolve_OutsideMembershipOrMappingWindowRejectsImplicitHistoricalUniverse()
    {
        var snapshot = Snapshot() with { Memberships = [new("default", "INDEX", SwitchDate)] };

        Assert.Throws<InvalidOperationException>(() => InstrumentCatalog.Resolve(snapshot, "INDEX", "Provider", Start));
        Assert.Throws<InvalidOperationException>(() => InstrumentCatalog.Resolve(Snapshot(), "INDEX", "Missing", SwitchDate));
        Assert.Throws<InvalidOperationException>(() => InstrumentCatalog.Resolve(Snapshot(), "Missing", "Provider", SwitchDate));
        Assert.Throws<InvalidOperationException>(() => InstrumentCatalog.Resolve(Snapshot(), "INDEX", "Provider", Start.AddDays(-1)));
    }

    [Test]
    public void Validate_OverlappingMappingsRejectsAmbiguousProviderIdentity()
    {
        var snapshot = Snapshot() with
        {
            ProviderMappings = [new("instrument-1", "Provider", "OLD", Start), new("instrument-1", "provider", "NEW", SwitchDate)]
        };

        Assert.Throws<ArgumentException>(() => InstrumentCatalog.Validate(snapshot));
    }

    [Test]
    public void Validate_ProviderSymbolReusedByTwoInstrumentsInSamePeriodRejectsConflation()
    {
        var snapshot = Snapshot();
        snapshot = snapshot with
        {
            Instruments = [snapshot.Instruments[0], snapshot.Instruments[0] with { Id = "instrument-2" }],
            ProviderMappings = [snapshot.ProviderMappings[0], snapshot.ProviderMappings[0] with { InstrumentId = "instrument-2" }]
        };

        Assert.Throws<ArgumentException>(() => InstrumentCatalog.Validate(snapshot));
    }

    [Test]
    public void Validate_OverlappingBindingsAndMembershipsRejectsAmbiguity()
    {
        var snapshot = Snapshot();

        Assert.Throws<ArgumentException>(() => InstrumentCatalog.Validate(snapshot with
        {
            Bindings = [snapshot.Bindings[0], snapshot.Bindings[0] with { ValidFrom = SwitchDate }]
        }));
        Assert.Throws<ArgumentException>(() => InstrumentCatalog.Validate(snapshot with
        {
            Memberships = [snapshot.Memberships[0], snapshot.Memberships[0] with { ValidFrom = SwitchDate }]
        }));
    }

    [TestCase("currency")]
    [TestCase("timezone")]
    [TestCase("calendar")]
    [TestCase("identity")]
    [TestCase("proxy")]
    [TestCase("period")]
    [TestCase("reference")]
    public void Validate_InvalidMetadataOrOrphanRelationRejectsCatalog(string defect)
    {
        var snapshot = Snapshot();
        snapshot = defect switch
        {
            "currency" => snapshot with { Instruments = [snapshot.Instruments[0] with { Currency = "123" }] },
            "timezone" => snapshot with { Instruments = [snapshot.Instruments[0] with { TimeZoneId = "Unknown/Zone" }] },
            "calendar" => snapshot with { Instruments = [snapshot.Instruments[0] with { TradingCalendarId = "" }] },
            "identity" => snapshot with { Instruments = [snapshot.Instruments[0], snapshot.Instruments[0]] },
            "proxy" => snapshot with { Bindings = [snapshot.Bindings[0] with { Rationale = "" }] },
            "period" => snapshot with { ProviderMappings = [snapshot.ProviderMappings[0] with { ValidTo = Start }] },
            _ => snapshot with { Bindings = [snapshot.Bindings[0] with { InstrumentId = "missing" }] }
        };

        Assert.Throws<ArgumentException>(() => InstrumentCatalog.Validate(snapshot));
    }

    [Test]
    public void Resolve_AdjacentBindingWindowsCanChangeProxyWithoutErasingEarlierInstrument()
    {
        var snapshot = Snapshot();
        snapshot = snapshot with
        {
            Instruments = [snapshot.Instruments[0], snapshot.Instruments[0] with { Id = "instrument-2", Symbol = "OTHER" }],
            ProviderMappings = [snapshot.ProviderMappings[0], new("instrument-2", "Provider", "OTHER", SwitchDate)],
            Bindings = [snapshot.Bindings[0] with { ValidTo = SwitchDate }, new("INDEX", "instrument-2", true, "New proxy", SwitchDate)]
        };

        Assert.That(InstrumentCatalog.Resolve(snapshot, "INDEX", "Provider", SwitchDate.AddDays(-1)).Instrument.Id,
            Is.EqualTo("instrument-1"));
        Assert.That(InstrumentCatalog.Resolve(snapshot, "INDEX", "Provider", SwitchDate).Instrument.Id,
            Is.EqualTo("instrument-2"));
    }

    private static InstrumentCatalogSnapshot Snapshot() => new("catalog-1",
        [new("instrument-1", "ETF", "Observed ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF")],
        [new("INDEX", "Research index")], [new("instrument-1", "Provider", "ETF", Start)],
        [new("INDEX", "instrument-1", true, "Research approximation", Start)], [new("default", "INDEX", Start)]);
}
