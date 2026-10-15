# ADR 0015: Selected documentary and collection owners

## Problem

Review of PR #22 reproduced three remaining composition gaps. Documentary evidence searched physical connections, including an uninitialized legacy industrial database. SEC recreated a journal/provenance/content owner independently of the selected Equity collection. DataHub wrote into configured default paths while native readers used a selected specialist provider.

## Decisions

- Each document collection exposes a nullable evidence reader and an exact document source reader. Provider-free federation resolves the selected News, Macro and Equity collections. A missing or temporally unavailable evidence version returns no match locally; checksum, quotation and cross-owner conflicts remain errors. The public resolver rejects a missing match. Exact document readers retain checksum and cross-owner identity checks. Native source routing and the News/Equity analysis facades consume these selected readers.
- Collections own the existing document snapshot schema required by their readers, even if the archive port is independently replaced. The same schema initializer is shared with the SQLite research archive; no table shape or migration version changes.
- The Equity collection exposes its cohesive SEC persistence port. The default SEC importer, report listing and exact filing reader resolve that owner. Startup initializes documentary and native filing schemas through the port. The SQLite adapter retains atomic filing projection/version/provenance/journal completion and the existing separate native-report transaction. It does not split these writes across independently selected adapters.
- The specialist provider supplies default document collections and local research archives for every domain, the combined Macro/News IDataHubStore under Macro, IMacroVintageStore under Macro, and INewsCandidateStore/INewsArticleReader under News. Native source stores/readers and these collection ports use the same selected domain connections. The SQLite provider accepts document text storage options; custom registrations supply their own options. Hosting no longer reconstructs these default collection adapters from fallback paths.
- Explicit keyed collections, archives and unkeyed port overrides still take precedence. Replacing an individual collection selects that documentary/SEC scope; replacing the specialist provider selects its default collection and native source set. Independently overriding a query or write port is not a global backend switch. Trading, budget, historical and platform feature ports retain their separately selected owners.

## Verification

Red checks reproduced both default and substituted documentary resolver failures, the selected Equity journal failure, the DataHub write/read mismatch, and the missing snapshot schema when only a collection was substituted. Green cases use real isolated SQLite databases and stub only upstream HTTP. They cover valid/future/missing evidence, bad hashes/quotations, conflicting owners, cancellation, persisted frozen evidence, selected SEC journal/full text/native facts/exact source reads with inline and external text, cached restart, and selected-provider Macro/News writes/readers/archive/restart without fallback collection tables. Existing rollback and idempotency suites remain active.

Release/Debug solution builds, NUnit suites, startup/restart checks, production formatting and both existing 80% coverage gates remain required. These changes do not add a storage engine, package, database path, SQL schema shape or cross-database transaction. Shared business-profile initialization (A03), migration/job coordination (A04), access (A05), measured memory bounds (A07) and coordinated recovery (A08) remain separate work.
