using AlgoTrader.HostV6;
using AlgoTrader.Testing;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
[Category("DataCertification")]
[Category("Offline")]
public sealed class DocumentTemporalCertificationTests
{
    private static readonly DateTimeOffset Published = new(2008, 9, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Collected = Published.AddDays(1);
    private SqliteTestDatabase? _database;
    private SqliteTestDatabase Database => _database ?? throw new InvalidOperationException("Fixture is not initialized.");

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(DocumentTemporalCertificationTests));
        await Archive().InitializeAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [TestCase(-1, 0)]
    [TestCase(0, 1)]
    [TestCase(1, 1)]
    [Property("CertificationCase", "LC-DOC-001")]
    public async Task ReadWindowAsync_LiveCaptureBoundary_UsesCollectionInsteadOfPublication(int ticks, int expectedCount)
    {
        // Arrange
        await Archive().SaveAsync(Snapshot(), CancellationToken.None);

        // Act
        var rows = await Archive().ReadWindowAsync(Published, Collected.AddTicks(ticks), 100, CancellationToken.None);

        // Assert
        Assert.That(rows.Documents, Has.Length.EqualTo(expectedCount));
        if (rows.Documents.Length > 0)
        {
            Assert.That(rows.Documents.Single().PublishedAt, Is.EqualTo(Published));
            Assert.That(rows.Documents.Single().FirstSeenAt, Is.EqualTo(Collected));
        }
    }

    [Test]
    [Property("CertificationCase", "LC-DOC-002")]
    public async Task SaveAsync_ExactSnapshotReplay_RetainsOneIdentityAndPayload()
    {
        // Arrange
        await Archive().SaveAsync(Snapshot(), CancellationToken.None);

        // Act
        await Archive().SaveAsync(Snapshot(), CancellationToken.None);
        var rows = await Archive().ReadWindowAsync(Published, Collected, 100, CancellationToken.None);

        // Assert
        Assert.That(rows.Documents, Has.Length.EqualTo(1));
        Assert.That(rows.Documents.Single().Id, Is.EqualTo("original"));
        Assert.That(rows.Documents.Single().Text, Is.EqualTo(Snapshot().Text));
    }

    [Test]
    [Property("CertificationCase", "LC-DOC-003")]
    public async Task ReadWindowAsync_LaterCorrection_PreservesOriginalTextAtEarlierCutoff()
    {
        // Arrange
        await Archive().SaveAsync(Snapshot(), CancellationToken.None);
        var corrected = Snapshot() with
        {
            Id = "correction", Text = "Revised synthetic inflation statement.",
            FirstAvailableAt = Collected.AddDays(1), CollectedAt = Collected.AddDays(1)
        };
        await Archive().SaveAsync(corrected, CancellationToken.None);

        // Act
        var before = await Archive().ReadWindowAsync(Published, Collected, 100, CancellationToken.None);
        var after = await Archive().ReadWindowAsync(Published, corrected.CollectedAt, 100, CancellationToken.None);

        // Assert
        Assert.That(before.Documents.Single().Text, Is.EqualTo(Snapshot().Text));
        Assert.That(after.Documents.Select(row => row.Text), Is.EqualTo(new[] { Snapshot().Text, corrected.Text }));
        Assert.That(after.Documents.Select(row => row.Id).Distinct().Count(), Is.EqualTo(2));
    }

    [TestCase("text")]
    [TestCase("publisher")]
    [TestCase("publication")]
    [Property("CertificationCase", "LC-DOC-004")]
    public async Task SaveAsync_ConflictingIdentity_RejectsTextOrMetadataRewrite(string changedField)
    {
        // Arrange
        var original = Snapshot();
        await Archive().SaveAsync(original, CancellationToken.None);
        var changed = changedField switch
        {
            "text" => original with { Text = "Conflicting future inflation statement." },
            "publisher" => original with { Publisher = "Different synthetic publisher" },
            "publication" => original with { PublishedAt = Published.AddHours(1) },
            _ => throw new ArgumentOutOfRangeException(nameof(changedField))
        };

        // Act / Assert
        Assert.ThrowsAsync<InvalidOperationException>(() => Archive().SaveAsync(changed, CancellationToken.None));
        var stored = (await Archive().ReadWindowAsync(Published, Collected, 100, CancellationToken.None)).Documents.Single();
        Assert.That(stored.Text, Is.EqualTo(original.Text));
        Assert.That(stored.Publisher, Is.EqualTo(original.Publisher));
        Assert.That(stored.PublishedAt, Is.EqualTo(original.PublishedAt));
    }

    [TestCase("before-publication")]
    [TestCase("after-collection")]
    [TestCase("backdated-live")]
    [TestCase("unproven-basis")]
    [Property("CertificationCase", "LC-DOC-005")]
    public async Task SaveAsync_InvalidProvenance_RejectsWithoutResearchEvidence(string invalidity)
    {
        // Arrange
        var original = Snapshot();
        var invalid = invalidity switch
        {
            "before-publication" => original with { FirstAvailableAt = Published.AddTicks(-1) },
            "after-collection" => original with { CollectedAt = Collected.AddTicks(-1) },
            "backdated-live" => original with { FirstAvailableAt = Published },
            "unproven-basis" => original with { AvailabilityBasis = "unproven" },
            _ => throw new ArgumentOutOfRangeException(nameof(invalidity))
        };

        // Act / Assert
        Assert.ThrowsAsync<ArgumentException>(() => Archive().SaveAsync(invalid, CancellationToken.None));
        Assert.That((await Archive().ReadWindowAsync(Published, Collected, 100, CancellationToken.None)).Documents, Is.Empty);
    }

    [Test]
    [Property("CertificationCase", "LC-DOC-006")]
    public async Task ReadWindowAsync_EquivalentOffsetCapture_UsesSameInstantAtBoundary()
    {
        // Arrange
        var offset = TimeSpan.FromHours(2);
        var snapshot = Snapshot() with
        {
            PublishedAt = Published.ToOffset(offset), FirstAvailableAt = Collected.ToOffset(offset), CollectedAt = Collected.ToOffset(offset)
        };
        await Archive().SaveAsync(snapshot, CancellationToken.None);

        // Act
        var before = await Archive().ReadWindowAsync(Published, Collected.AddTicks(-1), 100, CancellationToken.None);
        var boundary = await Archive().ReadWindowAsync(Published, Collected, 100, CancellationToken.None);

        // Assert
        Assert.That(before.Documents, Is.Empty);
        Assert.That(boundary.Documents.Single().FirstSeenAt, Is.EqualTo(Collected));
    }

    [Test]
    [Property("CertificationCase", "LC-DOC-007")]
    public async Task ReadWindowAsync_MetadataOnlyEvent_IsExcludedFromTextEvidence()
    {
        // Arrange
        await Archive().SaveAsync(Snapshot() with { Kind = "gdelt-metadata" }, CancellationToken.None);

        // Act
        var rows = await Archive().ReadWindowAsync(Published, Collected, 100, CancellationToken.None);

        // Assert
        Assert.That(rows.Documents, Is.Empty);
        Assert.That(rows.Coverage.MetadataExcluded, Is.EqualTo(1));
    }

    [Test]
    [Property("CertificationCase", "LC-DOC-008")]
    public async Task ReadWindowAsync_SnapshotTextTampering_RejectsUnverifiedEvidence()
    {
        // Arrange
        await Archive().SaveAsync(Snapshot(), CancellationToken.None);
        await using var connection = await Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE document_snapshots SET text='Tampered future policy statement' WHERE id='original';";
        await command.ExecuteNonQueryAsync();

        // Act / Assert
        Assert.ThrowsAsync<InvalidDataException>(() => Archive().ReadWindowAsync(Published, Collected, 100, CancellationToken.None));
    }

    private ResearchArchive Archive() => new(Database.ConnectionString);

    private static DocumentSnapshot Snapshot() => new("original", "https://example.org/synthetic-policy",
        "Original synthetic inflation statement.", "Synthetic publisher", Published, Collected, Collected, "live-collection");
}
