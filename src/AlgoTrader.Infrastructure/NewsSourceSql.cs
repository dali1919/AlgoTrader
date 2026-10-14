namespace AlgoTrader.Infrastructure;

internal static class NewsSourceSql
{
    internal const string Schema = """
        CREATE TABLE news_event_versions(id TEXT PRIMARY KEY,event_id TEXT NOT NULL,capture_id TEXT NOT NULL REFERENCES document_fetch_captures(id),
            available_ticks INTEGER NOT NULL,observed_ticks INTEGER NOT NULL,payload_json TEXT NOT NULL CHECK(json_valid(payload_json)),content_hash TEXT NOT NULL);
        CREATE INDEX news_events_cutoff ON news_event_versions(available_ticks,observed_ticks,event_id);
        CREATE TABLE news_article_refs(id TEXT PRIMARY KEY,url TEXT NOT NULL UNIQUE);
        CREATE TABLE news_event_article_links(event_version_id TEXT NOT NULL REFERENCES news_event_versions(id),article_id TEXT NOT NULL REFERENCES news_article_refs(id),
            PRIMARY KEY(event_version_id,article_id));
        CREATE TABLE news_article_document_links(article_id TEXT NOT NULL REFERENCES news_article_refs(id),version_id INTEGER NOT NULL REFERENCES document_extraction_versions(id),
            PRIMARY KEY(article_id,version_id));
        CREATE TRIGGER news_event_update BEFORE UPDATE ON news_event_versions BEGIN SELECT RAISE(ABORT,'Immutable news event'); END;
        CREATE TRIGGER news_event_delete BEFORE DELETE ON news_event_versions BEGIN SELECT RAISE(ABORT,'Immutable news event'); END;
        CREATE TRIGGER news_article_update BEFORE UPDATE ON news_article_refs BEGIN SELECT RAISE(ABORT,'Immutable article identity'); END;
        CREATE TRIGGER news_article_delete BEFORE DELETE ON news_article_refs BEGIN SELECT RAISE(ABORT,'Immutable article identity'); END;
        CREATE TRIGGER news_event_link_update BEFORE UPDATE ON news_event_article_links BEGIN SELECT RAISE(ABORT,'Immutable event article link'); END;
        CREATE TRIGGER news_event_link_delete BEFORE DELETE ON news_event_article_links BEGIN SELECT RAISE(ABORT,'Immutable event article link'); END;
        CREATE TRIGGER news_document_link_update BEFORE UPDATE ON news_article_document_links BEGIN SELECT RAISE(ABORT,'Immutable article document link'); END;
        CREATE TRIGGER news_document_link_delete BEFORE DELETE ON news_article_document_links BEGIN SELECT RAISE(ABORT,'Immutable article document link'); END;
        """;
}
