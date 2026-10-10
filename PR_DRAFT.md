Title: Convert smoke programs to NUnit tests, add test helpers, and prepare for CI

Summary:
- Converted several smoke-test console programs into NUnit test projects and test classes to allow dotnet test usage in CI.
- Added tests/AlgoTrader.Testing with mock helpers: MockHttpMessageHandler, EF InMemory helpers, HttpClientFactory helpers.
- Added InternalsVisibleTo attributes to projects that expose internals to test assemblies.
- Converted many test project files to IsTestProject and added NUnit test adapter and Microsoft.NET.Test.Sdk.
- Added example unit and integration tests.

Branch: dev/audit-fixes (local). Do not push without review.

Notes:
- No paid API calls; OpenAI calls are mocked in tests.
- Some program.cs top-level entries remain; Console-run smoke projects were converted gradually.
- Some warnings remain; see build logs.

Next steps:
- Review PR and push branch when ready.
- Consider separating quick unit runs vs longer integration suites in CI.

Commit: tests: convert smoke run programs to NUnit tests; add test helpers; InternalsVisibleTo for test assemblies; add unit/integration scaffolding
