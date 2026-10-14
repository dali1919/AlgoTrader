using System.Globalization;
using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

internal static class NativeDomainSourceVerifier
{
    internal static async Task VerifyAsync(SqliteConnection db, SqliteTransaction transaction, string connectionString,
        AnalysisContext context, AnalysisDataReference input, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", input.VersionId);
        if (input.Family == "document")
        {
            await VerifyDocumentAsync(db, transaction, connectionString, context, input, cancellationToken);
            return;
        }
        if (input.Family == "macro")
        {
            command.CommandText = "SELECT payload_json,content_hash FROM macro_source_versions WHERE id=$id";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new ArgumentException("Native macro source version is missing.");
            }
            var row = SqliteMacroSourceStore.Decode(reader.GetString(0), reader.GetString(1));
            VerifyReference(context, input, row.VersionId, reader.GetString(1), row.AvailableAtUtc, row.RecordedAtUtc, row.Series);
            return;
        }
        if (input.Family == "market")
        {
            command.CommandText = "SELECT id,payload_json,data_hash,captured_ticks FROM market_bar_revisions WHERE id=$id";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new ArgumentException("Native market source version is missing.");
            }
            var row = SqliteMarketObservationReader.Decode(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt64(3));
            VerifyReference(context, input, row.VersionId, row.ContentHash, row.AvailableAtUtc, row.RecordedAtUtc, row.Symbol);
            if (row.InstrumentId is null || row.CatalogVersionId is null)
            {
                throw new ArgumentException("Verified market inputs require an instrument and catalog version.");
            }
            await reader.DisposeAsync();
            var catalog = await new SqliteInstrumentCatalogStore(connectionString).GetAsync(row.CatalogVersionId, cancellationToken)
                ?? throw new ArgumentException("Market source catalog proof is absent.");
            var mapping = InstrumentCatalog.Resolve(catalog, row.Symbol, row.Provider, DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime));
            if (!string.Equals(mapping.Instrument.Id, row.InstrumentId, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(mapping.ProviderSymbol, row.SourceProviderSymbol, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Market source differs from its temporal catalog/provider mapping.");
            }
            command.CommandText = "SELECT created_at FROM instrument_catalog_versions WHERE id=$catalog";
            command.Parameters.AddWithValue("$catalog", row.CatalogVersionId);
            var created = DateTimeOffset.Parse((string)(await command.ExecuteScalarAsync(cancellationToken))!, CultureInfo.InvariantCulture);
            if (context.TemporalMode == "StrictObservedAsOf" && created > context.AsOfUtc)
            {
                throw new ArgumentException("Market catalog had not been observed at the analysis cutoff.");
            }
            return;
        }
        if (input.Family == "filing")
        {
            command.CommandText = "SELECT payload_json,content_hash FROM equity_filing_versions WHERE id=$id";
            CorporateReportSource row;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                if (!await reader.ReadAsync(cancellationToken) || ContentFingerprint.ComputeSha256Hex(reader.GetString(0)) != reader.GetString(1))
                {
                    throw new ArgumentException("Verified official filing version is missing or corrupt.");
                }
                row = JsonSerializer.Deserialize<CorporateReportSource>(reader.GetString(0)) ?? throw new InvalidDataException("Filing payload is absent.");
                VerifyReference(context, input, row.Id, reader.GetString(1), row.PublishedAtUtc, row.RecordedAtUtc, row.IssuerId);
            }
            if (row.Status != "complete")
            {
                throw new ArgumentException("Incomplete filing cannot be used as a complete analysis input.");
            }
            var descriptor = await new VerifiedDocumentContentReader(connectionString).GetDescriptorAsync(row.TextVersionId, cancellationToken);
            command.CommandText = "SELECT first_available_at FROM document_extraction_versions WHERE document_id || ':extraction:' || id=$text";
            command.Parameters.AddWithValue("$text", row.TextVersionId);
            var available = DateTimeOffset.Parse((string)(await command.ExecuteScalarAsync(cancellationToken))!, CultureInfo.InvariantCulture);
            await VerifyDocumentAsync(db, transaction, connectionString, context,
                new("document", row.TextVersionId, descriptor.ContentHash, available), cancellationToken);
            return;
        }
        if (input.Family == "agent-result")
        {
            command.CommandText = "SELECT payload_json,content_hash FROM agent_results WHERE id=$id";
            AgentResultEnvelope result;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                if (!await reader.ReadAsync(cancellationToken) || ContentFingerprint.ComputeSha256Hex(reader.GetString(0)) != reader.GetString(1))
                {
                    throw new ArgumentException("Verified parent agent result is missing or corrupt.");
                }
                result = AnalysisContractIntegrity.Canonicalize(JsonSerializer.Deserialize<AgentResultEnvelope>(reader.GetString(0))
                    ?? throw new InvalidDataException("Agent result payload is absent."));
                // Computation time is not a new external observation: parent inputs are already frozen at this cutoff.
                VerifyReference(context, input, result.Id, reader.GetString(1), result.Context.AsOfUtc, result.Context.AsOfUtc, null);
                if (!AnalysisContractIntegrity.Compatible(context, result.Context) || result.Status != "complete"
                    || !result.Context.TemporalPolicyVersion.StartsWith("native-source-", StringComparison.Ordinal))
                {
                    throw new ArgumentException("Parent result does not match this verified analysis context.");
                }
            }
            command.CommandText = "SELECT context_json,content_hash FROM agent_input_manifests WHERE id=$parent";
            command.Parameters.AddWithValue("$parent", result.Context.RequestKey);
            await using (var snapshot = await command.ExecuteReaderAsync(cancellationToken))
            {
                if (!await snapshot.ReadAsync(cancellationToken) || snapshot.GetString(0) != JsonSerializer.Serialize(result.Context)
                    || ContentFingerprint.ComputeSha256Hex(snapshot.GetString(0)) != snapshot.GetString(1))
                {
                    throw new ArgumentException("Parent result has no matching verified input snapshot.");
                }
            }
            return;
        }
        throw new ArgumentException("Unsupported verified source family.");
    }

    private static void VerifyReference(AnalysisContext context, AnalysisDataReference input, string id, string hash,
        DateTimeOffset available, DateTimeOffset recorded, string? scope)
    {
        if (input.VersionId != id || input.ContentHash != hash || input.AvailableAtUtc != available || available > context.AsOfUtc
            || context.TemporalMode == "StrictObservedAsOf" && recorded > context.AsOfUtc
            || scope is not null && !context.Scope.Contains(scope, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Native input differs from its identity, hash, scope or temporal availability.");
        }
    }

    private static async Task VerifyDocumentAsync(SqliteConnection db, SqliteTransaction transaction, string connectionString,
        AnalysisContext context, AnalysisDataReference input, CancellationToken cancellationToken)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT v.content_hash,v.first_available_at,v.extraction_status,v.document_type,v.capture_id,c.captured_ticks,s.recorded_ticks
            FROM document_extraction_versions v JOIN document_fetch_captures c ON c.id=v.capture_id
            JOIN document_extraction_manifest_seals s ON s.version_id=v.id
            WHERE v.document_id || ':extraction:' || v.id=$id;
            """;
        command.Parameters.AddWithValue("$id", input.VersionId);
        string captureId;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken) || reader.GetString(2) != "complete" || reader.GetString(3) == "gdelt-metadata")
            {
                throw new ArgumentException("Document input requires an exact complete version and a sealed extraction manifest.");
            }
            var available = DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture);
            var recorded = new DateTimeOffset(Math.Max(reader.GetInt64(5), reader.GetInt64(6)), TimeSpan.Zero);
            VerifyReference(context, input, input.VersionId, reader.GetString(0), available, recorded, null);
            captureId = reader.GetString(4);
        }
        var capture = await new SqliteDocumentProvenanceStore(connectionString).GetCaptureAsync(captureId, cancellationToken);
        if (capture is not { RawComplete: true, RawBytes: not null, Error: null })
        {
            throw new ArgumentException("Document input has no complete retained source capture.");
        }
        var manifest = await new SqliteDocumentManifestReader(connectionString).ReadManifestAsync(input.VersionId, cancellationToken);
        if (manifest is null || !manifest.SourceCaptureComplete || manifest.Truncated || manifest.FailedPages > 0 || manifest.OcrPendingPages > 0
            || manifest.TotalPages != manifest.ProcessedPages)
        {
            throw new ArgumentException("Document input has unresolved extraction gaps.");
        }
    }
}
