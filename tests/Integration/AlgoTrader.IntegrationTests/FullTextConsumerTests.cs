using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Host.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class FullTextConsumerTests
{
    private static readonly DateTimeOffset Available = new(2020, 1, 2, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://example.org/report.pdf";
    private const string Text = "Inflation تونس 日本 😀. The report contains complete economic evidence. FINAL_MARKER";

    [TestCase(false)]
    [TestCase(true)]
    public async Task AppendAsync_InlineOrCompressedVersion_LoadsExactTextAfterRestartAndDeduplicates(bool external)
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullTextConsumerTests));
        var id = await SeedAsync(database, Text, external);
        var loader = new VerifiedDocumentContentReader(database.ConnectionString);

        var descriptor = await loader.GetDescriptorAsync(id, CancellationToken.None);
        var text = await loader.ReadTextAsync(id, CancellationToken.None);

        Assert.That(text, Is.EqualTo(Text));
        Assert.That(descriptor.ContentHash, Is.EqualTo(ContentFingerprint.ComputeSha256Hex(Text)));
        Assert.That(descriptor.StorageMode, Is.EqualTo(external ? "external" : "inline"));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT text FROM document_extraction_versions WHERE document_id='full-document'";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(external ? "" : Text));
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_versions WHERE document_id='full-document'";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
    }

    [Test]
    public async Task ReadWindowAsync_CompressedContent_ResearchAndEvidenceReadEntireVersionAtExactCutoff()
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullTextConsumerTests));
        var id = await SeedAsync(database, Text, true);
        var archive = new ResearchArchive(database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        var store = new SqliteEventEvidenceStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);

        var before = await archive.ReadWindowAsync(Available.AddDays(-1), Available.AddTicks(-1), 10, CancellationToken.None);
        var boundary = await archive.ReadWindowAsync(Available.AddDays(-1), Available, 10, CancellationToken.None);
        var proof = await store.SaveAsync(new("proof", "event", "macro", true, Available, "reviewer", "manual", "Complete text evidence",
            [new(id, ContentFingerprint.ComputeSha256Hex(Text), "FINAL_MARKER")]), CancellationToken.None);

        Assert.That(before.Documents, Is.Empty);
        Assert.That(boundary.Documents.Single().Text, Is.EqualTo(Text));
        Assert.That(proof.Evidence.Single().ContentHash, Is.EqualTo(ContentFingerprint.ComputeSha256Hex(Text)));
        using var http = new HttpClient();
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        Assert.That((await adapter.ReadDocumentsAsync(Available, 10, CancellationToken.None)).Single().Text, Is.EqualTo(Text));
    }

    [Test]
    public async Task ReadTextAsync_LargeTextOrResponseLimit_RestoresLastCharacterOrThrowsExplicitLimit()
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullTextConsumerTests));
        var text = string.Concat(Enumerable.Repeat(Text + "\n", 5000)) + "LAST_PAGE";
        var id = await SeedAsync(database, text, true);
        var loader = new VerifiedDocumentContentReader(database.ConnectionString);

        Assert.That(await loader.ReadTextAsync(id, CancellationToken.None), Is.EqualTo(text));
        Assert.ThrowsAsync<ContentReadLimitExceededException>(() => loader.ReadTextAsync(id, CancellationToken.None, 10));
        Assert.ThrowsAsync<KeyNotFoundException>(() => loader.ReadTextAsync("missing:extraction:1", CancellationToken.None));
    }

    [Test]
    public async Task ReadTextAsync_CompressedPayloadTampered_RejectsCorruptionAndDatabaseProtectsNormalUpdates()
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullTextConsumerTests));
        var id = await SeedAsync(database, Text, true);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE document_content_payloads SET body=zeroblob(stored_byte_count)";
        Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => command.ExecuteNonQueryAsync());
        command.CommandText = "DROP TRIGGER immutable_document_content_update; UPDATE document_content_payloads SET body=zeroblob(stored_byte_count)";
        await command.ExecuteNonQueryAsync();

        Assert.ThrowsAsync<InvalidDataException>(() => new VerifiedDocumentContentReader(database.ConnectionString).ReadTextAsync(id, CancellationToken.None));
    }

    [TestCase("x")]
    [TestCase("\uFEFFLegacy UTF-8 signature text 😀")]
    public async Task ReadTextAsync_IdentityPayloadOrLegacySignature_PreservesCanonicalCharacters(string text)
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullTextConsumerTests));
        var id = await SeedAsync(database, text, true);
        var reader = new VerifiedDocumentContentReader(database.ConnectionString);

        Assert.That(await reader.ReadTextAsync(id, CancellationToken.None), Is.EqualTo(text));
        Assert.That(await reader.ReadTextAsync("full-document", CancellationToken.None), Is.EqualTo(text));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadTextAsync(id, CancellationToken.None, 0));
        var limited = new VerifiedDocumentContentReader(database.ConnectionString, new ContentStorageOptions { MaximumDecodedBytes = 1 });
        if (text.Length > 1)
        {
            Assert.ThrowsAsync<ContentReadLimitExceededException>(() => limited.OpenFullTextUtf8Async(id, CancellationToken.None));
        }
    }

    [Test]
    public async Task ReadTextAsync_HttpStreamingEndpoint_ReturnsCompleteUtf8WithHashAndExplicitFailures()
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullTextConsumerTests));
        var id = await SeedAsync(database, Text, true);
        var controller = new DocumentContentController(new VerifiedDocumentContentReader(database.ConnectionString))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var response = (FileStreamResult)await controller.ReadTextAsync(id, CancellationToken.None);
        await using var stream = response.FileStream;
        using var textReader = new StreamReader(stream);
        Assert.That(await textReader.ReadToEndAsync(), Is.EqualTo(Text));
        Assert.That(controller.Response.Headers.ETag.ToString(), Is.EqualTo("\"" + ContentFingerprint.ComputeSha256Hex(Text) + "\""));
        Assert.That(await controller.ReadTextAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.ReadTextAsync("", CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        var limited = new DocumentContentController(new VerifiedDocumentContentReader(database.ConnectionString,
            new ContentStorageOptions { MaximumDecodedBytes = 1 }));
        Assert.That(((ObjectResult)await limited.ReadTextAsync(id, CancellationToken.None)).StatusCode, Is.EqualTo(413));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "DROP TRIGGER immutable_document_content_update; UPDATE document_content_payloads SET body=zeroblob(stored_byte_count)";
        await command.ExecuteNonQueryAsync();
        Assert.That(((ObjectResult)await controller.ReadTextAsync(id, CancellationToken.None)).StatusCode, Is.EqualTo(422));
    }

    private static async Task<string> SeedAsync(SqliteTestDatabase database, string text, bool external)
    {
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        var attempt = await provenance.BeginAttemptAsync(Url, "fulltext-test", DateTimeOffset.UtcNow, CancellationToken.None);
        await provenance.SaveCaptureAsync(new("capture", Url, Url, DateTimeOffset.UtcNow, 200, "application/pdf", null, null, new byte[] { 1 }, true, null), CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var transaction = (Microsoft.Data.Sqlite.SqliteTransaction)await db.BeginTransactionAsync();
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher) VALUES('full-document','test',$url,$at,$at,$at,$text,'Publisher')";
        command.Parameters.AddWithValue("$url", Url);
        command.Parameters.AddWithValue("$at", Available.ToString("O"));
        command.Parameters.AddWithValue("$text", text);
        await command.ExecuteNonQueryAsync();
        var options = new DocumentTextStorageOptions { EnableExternalTextWrites = external, ExternalTextThresholdBytes = 1 };
        var first = await DocumentVersionWriter.AppendAsync(db, transaction, "full-document", Url, Available, Available, text,
            "article", "complete", "test-v1", "capture", attempt, "archive-capture-reconstruction", "archive-capture-not-publication", "capture", CancellationToken.None,
            storageOptions: options);
        var repeated = await DocumentVersionWriter.AppendAsync(db, transaction, "full-document", Url, Available, Available, text,
            "article", "complete", "test-v1", "capture", attempt, "archive-capture-reconstruction", "archive-capture-not-publication", "capture", CancellationToken.None,
            storageOptions: options);
        Assert.That(repeated, Is.EqualTo(first));
        await transaction.CommitAsync();
        return $"full-document:extraction:{first}";
    }
}
