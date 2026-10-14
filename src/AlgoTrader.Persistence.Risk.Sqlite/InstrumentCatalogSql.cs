namespace AlgoTrader.Infrastructure;

internal static class InstrumentCatalogSql
{
    public const string SchemaSql = """
        CREATE TABLE instrument_catalog_versions(
            id TEXT PRIMARY KEY NOT NULL, payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),
            content_hash TEXT NOT NULL, created_at TEXT NOT NULL);
        CREATE TABLE catalog_instruments(
            catalog_version_id TEXT NOT NULL REFERENCES instrument_catalog_versions(id),
            id TEXT NOT NULL COLLATE NOCASE, symbol TEXT NOT NULL, name TEXT NOT NULL,
            currency TEXT NOT NULL CHECK(currency GLOB '[A-Z][A-Z][A-Z]'), exchange TEXT NOT NULL,
            time_zone_id TEXT NOT NULL, asset_class TEXT NOT NULL, trading_calendar_id TEXT NOT NULL,
            PRIMARY KEY(catalog_version_id, id));
        CREATE TABLE catalog_research_assets(
            catalog_version_id TEXT NOT NULL REFERENCES instrument_catalog_versions(id),
            id TEXT NOT NULL COLLATE NOCASE, name TEXT NOT NULL, PRIMARY KEY(catalog_version_id, id));
        CREATE TABLE catalog_provider_mappings(
            catalog_version_id TEXT NOT NULL, instrument_id TEXT NOT NULL COLLATE NOCASE,
            provider TEXT NOT NULL COLLATE NOCASE, provider_symbol TEXT NOT NULL COLLATE NOCASE,
            valid_from TEXT NOT NULL, valid_to TEXT NULL CHECK(valid_to IS NULL OR valid_to > valid_from),
            PRIMARY KEY(catalog_version_id, instrument_id, provider, valid_from),
            FOREIGN KEY(catalog_version_id, instrument_id) REFERENCES catalog_instruments(catalog_version_id, id));
        CREATE TABLE catalog_research_bindings(
            catalog_version_id TEXT NOT NULL, research_asset_id TEXT NOT NULL COLLATE NOCASE,
            instrument_id TEXT NOT NULL COLLATE NOCASE, is_proxy INTEGER NOT NULL CHECK(is_proxy IN (0,1)),
            rationale TEXT NULL CHECK(is_proxy=0 OR (rationale IS NOT NULL AND LENGTH(TRIM(rationale))>0)),
            valid_from TEXT NOT NULL, valid_to TEXT NULL CHECK(valid_to IS NULL OR valid_to > valid_from),
            PRIMARY KEY(catalog_version_id, research_asset_id, valid_from),
            FOREIGN KEY(catalog_version_id, research_asset_id) REFERENCES catalog_research_assets(catalog_version_id, id),
            FOREIGN KEY(catalog_version_id, instrument_id) REFERENCES catalog_instruments(catalog_version_id, id));
        CREATE TABLE catalog_universe_memberships(
            catalog_version_id TEXT NOT NULL, universe_id TEXT NOT NULL COLLATE NOCASE,
            research_asset_id TEXT NOT NULL COLLATE NOCASE, valid_from TEXT NOT NULL,
            valid_to TEXT NULL CHECK(valid_to IS NULL OR valid_to > valid_from),
            PRIMARY KEY(catalog_version_id, universe_id, research_asset_id, valid_from),
            FOREIGN KEY(catalog_version_id, research_asset_id) REFERENCES catalog_research_assets(catalog_version_id, id));
        CREATE TRIGGER immutable_instrument_catalog BEFORE UPDATE ON instrument_catalog_versions
        BEGIN SELECT RAISE(ABORT, 'Catalog snapshots are immutable'); END;
        CREATE TRIGGER provider_mapping_no_overlap BEFORE INSERT ON catalog_provider_mappings
        WHEN EXISTS(SELECT 1 FROM catalog_provider_mappings current
            WHERE current.catalog_version_id=NEW.catalog_version_id AND current.provider=NEW.provider
              AND (current.instrument_id=NEW.instrument_id OR current.provider_symbol=NEW.provider_symbol)
              AND (current.valid_to IS NULL OR NEW.valid_from<current.valid_to)
              AND (NEW.valid_to IS NULL OR current.valid_from<NEW.valid_to))
        BEGIN SELECT RAISE(ABORT, 'Ambiguous provider mapping'); END;
        CREATE TRIGGER research_binding_no_overlap BEFORE INSERT ON catalog_research_bindings
        WHEN EXISTS(SELECT 1 FROM catalog_research_bindings current
            WHERE current.catalog_version_id=NEW.catalog_version_id AND current.research_asset_id=NEW.research_asset_id
              AND (current.valid_to IS NULL OR NEW.valid_from<current.valid_to)
              AND (NEW.valid_to IS NULL OR current.valid_from<NEW.valid_to))
        BEGIN SELECT RAISE(ABORT, 'Ambiguous research binding'); END;
        CREATE TRIGGER universe_membership_no_overlap BEFORE INSERT ON catalog_universe_memberships
        WHEN EXISTS(SELECT 1 FROM catalog_universe_memberships current
            WHERE current.catalog_version_id=NEW.catalog_version_id AND current.universe_id=NEW.universe_id
              AND current.research_asset_id=NEW.research_asset_id
              AND (current.valid_to IS NULL OR NEW.valid_from<current.valid_to)
              AND (NEW.valid_to IS NULL OR current.valid_from<NEW.valid_to))
        BEGIN SELECT RAISE(ABORT, 'Ambiguous universe membership'); END;
        """;

    public const string InsertVersionSql = """
        INSERT INTO instrument_catalog_versions(id, payload_json, content_hash, created_at)
        VALUES($id, $json, $hash, $created) ON CONFLICT(id) DO NOTHING;
        """;
    public const string ReadVersionSql = "SELECT payload_json, content_hash FROM instrument_catalog_versions WHERE id=$id;";
    public const string InsertRelationsSql = """
        INSERT INTO catalog_instruments
        SELECT $id, json_extract(value,'$.Id'), json_extract(value,'$.Symbol'), json_extract(value,'$.Name'),
            json_extract(value,'$.Currency'), json_extract(value,'$.Exchange'), json_extract(value,'$.TimeZoneId'),
            json_extract(value,'$.AssetClass'), json_extract(value,'$.TradingCalendarId') FROM json_each($json,'$.Instruments');
        INSERT INTO catalog_research_assets
        SELECT $id, json_extract(value,'$.Id'), json_extract(value,'$.Name') FROM json_each($json,'$.ResearchAssets');
        INSERT INTO catalog_provider_mappings
        SELECT $id, json_extract(value,'$.InstrumentId'), json_extract(value,'$.Provider'),
            json_extract(value,'$.ProviderSymbol'), json_extract(value,'$.ValidFrom'), json_extract(value,'$.ValidTo')
        FROM json_each($json,'$.ProviderMappings');
        INSERT INTO catalog_research_bindings
        SELECT $id, json_extract(value,'$.ResearchAssetId'), json_extract(value,'$.InstrumentId'),
            json_extract(value,'$.IsProxy'), json_extract(value,'$.Rationale'),
            json_extract(value,'$.ValidFrom'), json_extract(value,'$.ValidTo') FROM json_each($json,'$.Bindings');
        INSERT INTO catalog_universe_memberships
        SELECT $id, json_extract(value,'$.UniverseId'), json_extract(value,'$.ResearchAssetId'),
            json_extract(value,'$.ValidFrom'), json_extract(value,'$.ValidTo') FROM json_each($json,'$.Memberships');
        """;
}
