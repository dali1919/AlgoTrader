# Coding guidelines adoption

`AGENTS.md` defines the development conventions. `.editorconfig` supplies editor and formatter settings. Both files are included in the Visual Studio solution items.

Code identifiers, comments, commit messages, pull requests, and new documentation must be written in English. User-facing development explanations remain in French.

## Refactoring scope

Production types are split into matching files. Nested implementation helpers remain scoped to their owners to avoid increasing the public surface. Control-flow blocks use braces and expanded statements, and private fields follow `_camelCase`. Numerical notation inside quantitative formulas is preserved where renaming would reduce clarity. Existing public identifiers, routes, JSON fields, SQL schemas, package versions, and financial calculations are preserved.

The document-analysis coordinator depends on `IExtractionCache` and `IMonthlyDocumentQuota`. SQLite implementations belong to Infrastructure; Application no longer references Microsoft.Data.Sqlite. Dependency injection and the existing cache/quota regression tests use these contracts. This is an incremental cleanup of the existing architecture, not a rewrite of all legacy persistence components.

Existing regression projects are executable console suites rather than NUnit projects. They remain executable in CI; `dotnet test` alone does not execute their assertions. New test projects should follow the NUnit convention in AGENTS.md. This refactoring does not introduce a test-framework dependency solely to migrate existing checks.

## Verification

Run from the repository root:

```bash
dotnet build AlgoTrader.sln --configuration Release --warnaserror
dotnet test AlgoTrader.sln --configuration Release --no-build
dotnet format whitespace src --folder --verify-no-changes
```

Run the console regression commands in `.github/workflows/ci.yml` as well, including the ingestion/cache/quota suite and `scripts/test-host-startup.py`. These checks cover the persistence boundary and actual dependency injection at startup.

The formatter verifies whitespace rules. Naming, architecture, one-type-per-file organization, clarity, and meaningful test design still require review; EditorConfig suggestions are not a substitute for those checks.
