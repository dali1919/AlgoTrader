# .NET Development Guidelines

## Context and scope
- Existing .NET 8 solution containing ASP.NET Core APIs, console applications, and libraries.
- Follow Clean Architecture and the existing layered structure.
- Read the relevant code and existing conventions before making changes.
- Apply these rules to new or modified code; avoid reformatting unrelated files.
- Do not change the .NET version, architecture, or dependencies unless required by the task.
- Follow .editorconfig. Report conflicts with these instructions.

## Communication
- Explain changes in French.
- Write code identifiers, comments, commit messages, pull requests, and documentation in English.
- Comment on non-obvious decisions rather than restating the code.
- Finish with a summary of changes and verification results; identify checks that could not be run.

## Naming
- Use PascalCase for classes, records, structs, enums, methods, properties, and constants: CustomerService, MaximumRetryCount.
- Prefix interfaces with I: ICustomerService.
- Use camelCase for parameters and local variables: customerId.
- Use _camelCase for private fields: _customerService.
- Add the Async suffix to asynchronous methods returning Task or ValueTask, except when an existing contract requires a different signature.
- Use descriptive English names and avoid ambiguous abbreviations.

## Formatting and C# style
- Declare one type per file: class, interface, record, struct, or enum. Match the file name to the type name.
- Use 4 spaces for indentation, without tabs.
- Consistently indent nested blocks and continuation lines in multiline expressions, calls, and method chains.
- Place opening braces on a new line and use braces even for single-statement blocks.
- Write one statement per line; do not combine multiple statements on the same line. This rule does not split the clauses of a for loop header.
- Add spaces around operators and after the if, for, foreach, and while keywords.
- Prefer file-scoped namespaces.
- Place using directives at the top of the file, outside the namespace, with System directives first.
- Use var when the type is apparent; otherwise, specify the type explicitly.
- Prefer C# type keywords: int, string, bool.
- Use readonly for fields that do not change after construction.
- Use expression-bodied methods (=>) for short methods when they remain readable.
- Prioritize readability over brevity: use descriptive names, intermediate steps, and line breaks when they improve understanding.
- Break down complex expressions and avoid nested ternary expressions or hard-to-read method chains.
- Prefer simple, readable code over unnecessary abstractions. Use a regular method body instead of => when it improves readability.

## Nullable references and asynchronous code
- Use nullable annotations and explicitly handle missing values.
- If nullable reference types are not enabled, propose enabling them as a separate change; do not modify the entire solution for a local task.
- Avoid the null-forgiving operator (!) unless justified.
- Use async/await for asynchronous I/O operations.
- Avoid .Result and .Wait() in asynchronous flows.
- Pass CancellationToken to operations that support it.
- Avoid async void except for event handlers that require it.

## Architecture and persistence
- Respect existing layer boundaries and dependencies.
- Keep the domain independent of EF Core, ADO.NET, and API or console interfaces.
- Keep controllers focused on HTTP: request validation, service calls, and responses.
- Place business logic in the layers defined by the existing architecture.
- Follow existing dependency injection conventions.
- Place EF Core and ADO.NET implementations in Infrastructure according to the solution structure.
- Preserve each feature's existing data access mechanism unless a change is explicitly needed.
- Parameterize ADO.NET SQL queries; never concatenate user input into SQL.
- Follow existing conventions for transactions and connection and DbContext lifetimes.
- Add a dependency only for a concrete need and explain the choice.

## Errors and logging
- Do not hide exceptions with empty catch blocks.
- Use the existing logging mechanism and structured messages with named parameters.
- Never log secrets or sensitive data.

## Tests and verification
- Minimize GitHub Actions compute and storage costs for every change. Validate locally first, batch related fixes into one reviewed push, and do not rerun successful jobs; retry only a failed job when a retry is justified.
- Run automatic branch validation through pull requests; restrict push workflows to master to avoid duplicate push/PR execution. Cancel superseded runs within the same workflow, event and ref. Keep finite job timeouts, dependency download caches, and short explicit artifact retention (7 days for routine reports, at most 14 days for certification/research dossiers unless specifically authorized).
- Reuse existing acceptance coverage instead of adding overlapping solution builds or workflows. Preserve blocking global and changed-source coverage gates at 80%, test discovery and financial/data integrity controls. Never save Actions minutes by disabling a required check, hiding failures, narrowing production coverage, or skipping acceptance tests.
- Keep runner costs in mind: prefer Linux unless a real platform-specific check needs Windows. Scope expensive research pilots to relevant changes or explicit dispatch. Keep long-lived scientific evidence outside Actions artifact storage; do not delete existing evidence or change account budgets without a concrete request.
- Apply TDD to every behavior change: write a meaningful failing test first, verify the failure, implement the smallest correction, then refactor with the tests passing. Record the red and green checks in the PR.
- Maintain at least 80% global production C# line coverage and 80% changed-source line coverage. Keep both CI gates blocking; do not narrow the denominator, exclude production projects, or weaken assertions to meet the thresholds.
- Prioritize financial boundary cases, point-in-time availability, data quality and integrity, and end-to-end workflows using real isolated test databases. Mock external network services, not database IO.
- Use NUnit and the existing testing tools.
- Name tests MethodName_Scenario_ExpectedResult.
- Organize tests into Arrange / Act / Assert sections separated by blank lines.
- Add or update tests when behavior changes; cover relevant success cases, errors, and edge cases.
- From the appropriate directory, run dotnet build for the solution and dotnet test for the affected test projects.
- Use explicit solution or project paths when multiple solutions or projects exist.
- Never report a check as successful unless it was actually run.


