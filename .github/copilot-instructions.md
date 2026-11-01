# GitHub Copilot Instructions

Follow the repository-wide rules in [AGENTS.md](../AGENTS.md) and formatting settings in [.editorconfig](../.editorconfig).

Use the existing project boundaries and dependencies. Do not impose a new architecture or add packages without a concrete need and a corresponding change to the solution.

Tests use NUnit with `[Test]` and the repository's existing assertions and mocks. Do not use xUnit attributes such as `[Fact]`. Keep executable smoke checks runnable with `dotnet run`; for NUnit projects, CI must verify that at least one test was discovered.

Keep code, identifiers, comments, commit messages, pull request text, and documentation in English. Explain non-obvious decisions in comments.

