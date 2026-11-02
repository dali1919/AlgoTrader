# AlgoTrader Agent Instructions

Deliver the simplest complete solution that meets the task objective, with appropriate evidence that it works.

## Task completion and autonomy
- Establish observable acceptance criteria from the user's requested outcome before implementing. For small tasks, a brief working checklist is sufficient.
- Complete the authorized path end to end: implementation, callers, dependency injection, configuration, persistence, API or UI exposure where relevant, validation, and affected documentation.
- Continue through the required steps without stopping at a plan, a scaffold, compilation alone, or an offer to implement the remainder.
- Resolve routine implementation choices using repository evidence. Investigate and fix introduced defects and directly blocking failures within scope; keep unrelated work separate.
- Do not leave essential TODOs, unconnected implementations, placeholder results, or synthetic data presented as real evidence.
- If an external dependency blocks completion, finish independent work and report the exact blocker, its impact, completed checks, and remaining acceptance criteria.
- Before declaring completion, review the diff and demonstrate the requested behavior at the relevant entry point. Distinguish implemented, locally tested, CI-validated, real-data validated, and prospectively validated.
- Prepare reviewable changes on a task branch. Merge remains a separate review decision unless explicitly authorized.

## Implementation simplicity
- Choose the least complex implementation that fully meets the current requirements and existing architectural boundaries.
- Reuse existing services, contracts, configuration, and utilities before introducing alternatives.
- Add abstractions, extension points, layers, packages, and configuration only for a concrete current need; explain material tradeoffs.
- Prefer clear control flow, small cohesive methods, and explicit data contracts. Avoid speculative generalization and unnecessary indirection.
- Simplify touched code when it directly helps the task, while avoiding unrelated rewrites or formatting churn.
- Preserve point-in-time controls, financial correctness, provenance, and meaningful tests when simplifying.
- Verify that referenced APIs and dependency symbols actually exist; inspect the current code or documentation rather than inventing them.

## Context and specialized guidance
- Read only the code and documentation needed for the task; do not reload the whole repository or every report before each edit.
- Use [Clean Architecture](docs/CLEAN_ARCHITECTURE.md) for layer boundaries and [coding guidelines](docs/CODING_GUIDELINES.md) alongside the C# rules below.
- For data providers and ingestion, consult [provider guidance](docs/DATA_PROVIDERS.md) and the [certification scope and evidence](docs/certification/README.md).
- For training, backtests, and model comparisons, consult [research validation](docs/RESEARCH_VALIDATION.md). For the independent forward audit, use [forward validation usage](docs/FORWARD_VALIDATION_USAGE.md).
- Keep permanent instructions concise. Put detailed reusable procedures in linked documentation and update affected references when behavior changes; do not duplicate historical experiment reports here.

## Quantitative research and data integrity
- Use only information available at the prediction cutoff. Respect publication/first-availability timestamps, revisions, and label maturity; a reporting period end does not prove fundamental data availability.
- Distinguish strict observed-as-of data from historical reconstruction and current-vintage backfills. Never silently promote reconstruction or existing limited certification to a broader scope.
- Fit preprocessing, imputation, feature selection, calibration, and hyperparameters using only the eligible training/validation data for each chronological fold.
- Use chronological walk-forward evaluation with label-interval purge and embargo where required by the target. Do not use random train/test splits as evidence of prospective time-series performance.
- Compare technical-only, fundamental-only, combined models, and simple baselines on identical evaluation keys, horizons, eligible observations, execution assumptions, and costs. Report exclusions and coverage explicitly.
- Keep inspected development samples separate from untouched holdouts and prospective forecasts. Freeze the protocol before examining the corresponding outcomes.
- Record source commit, configuration, seed where applicable, universe and eligibility rules, input identities/hashes, provider lineage, folds, dates, exclusions, and output metrics for reproducible experiments.
- Preserve data quality failures and quarantine evidence. Do not silently fill missing prices, substitute instruments, discard inconvenient assets, or change adjustment/provider rules to improve a result.
- State return, currency, annualization, adjustment, and execution conventions. Use feasible execution timing and explicit fees/slippage when claiming economic performance.
- Account for overlapping horizons, correlated assets, uncertainty, and repeated trials. A green CI, high coverage, or favorable backtest alone does not establish a predictive or trading advantage.

Corporate debt must satisfy the shared [source-bound accounting qualification](docs/DEBT_QUALIFICATION.md) before entering debt ratios, preprocessing or studies. Never bypass it with issuer tag lists, accession approvals, residuals or imputation.

## Efficient validation and GitHub Actions costs
- Minimize GitHub Actions compute and storage costs for every change. Validate locally first, batch related fixes into one reviewed push, and do not rerun successful jobs; retry only a failed job when a retry is justified.
- Run automatic branch validation through pull requests; restrict push workflows to master to avoid duplicate push/PR execution. Cancel superseded runs within the same workflow, event and ref. Keep finite job timeouts, dependency download caches, and short explicit artifact retention (7 days for routine reports, at most 14 days for certification/research dossiers unless specifically authorized).
- Reuse existing acceptance coverage instead of adding overlapping solution builds or workflows. Preserve blocking global and changed-source coverage gates at 80%, test discovery and financial/data integrity controls. Never save Actions minutes by disabling a required check, hiding failures, narrowing production coverage, or skipping acceptance tests.
- Keep runner costs in mind: prefer Linux unless a real platform-specific check needs Windows. Scope expensive research pilots to relevant changes or explicit dispatch. Keep long-lived scientific evidence outside Actions artifact storage; do not delete existing evidence or change account budgets without a concrete request.
- See [CI resource policy](docs/CI_RESOURCE_POLICY.md) for current triggers, cache ownership, retention, and measured limitations.
- Choose validation from the changed behavior and dependency impact. Start with the smallest meaningful local checks, then broaden for shared contracts, persistence, integration, or unresolved failures.
- Documentation-only changes require a content/diff and reference review; do not run model training or full C# suites solely for prose changes. Follow any required repository CI gates.
- Capture build/test output and exit codes once. Inspect retained logs before retrying; repeat only after a relevant change, new evidence, or a diagnosed transient failure.
- Use explicit project paths and focused test filters during iteration. Build the solution when integration impact requires it or the task's required checks demand it.
- Reuse restore/build outputs only when still valid for the same source, configuration, target, and dependencies; use --no-build/--no-restore only after successful prerequisites.
- Batch related edits and local checks before pushing. Avoid incremental pushes and workflow re-runs used merely to inspect progress.
- Keep heavyweight real-data collection, training, backtests, and research campaigns separate from routine PR checks using explicit manual or appropriately scheduled triggers.
- Preserve required check reporting for documentation-only/path-filtered changes. Never leave a required check pending indefinitely or claim skipped validation was executed.
- Fix the failing job's cause and re-run only the necessary scope when supported. Do not repeatedly restart all workflows without a diagnosis.
- These rules govern future execution and CI edits; they do not themselves change workflow triggers, caches, schedules, or billing.

## Code Review Rules
- Flag incomplete wiring or missing acceptance criteria, unnecessary complexity, future-data leakage, unfair evaluation cohorts, silent data substitutions, and unsupported performance or certification claims.
- For CI changes, check duplicate triggers, required check completion, preserved coverage/test discovery, and unnecessary heavyweight work.
- Report concrete actionable findings with affected behavior and evidence. Leave routine formatting enforcement to the existing tooling.

# C# and .NET Development Guidelines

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
- Apply TDD to every behavior change: write a meaningful failing test first, verify the failure, implement the smallest correction, then refactor with the tests passing. Record the red and green checks in the PR.
- Maintain at least 80% global production C# line coverage and 80% changed-source line coverage. Keep both CI gates blocking; do not narrow the denominator, exclude production projects, or weaken assertions to meet the thresholds.
- Prioritize financial boundary cases, point-in-time availability, data quality and integrity, and end-to-end workflows using real isolated test databases. Mock external network services, not database IO.
- Use NUnit and the existing testing tools.
- Name tests MethodName_Scenario_ExpectedResult.
- Organize tests into Arrange / Act / Assert sections separated by blank lines.
- Add or update tests when behavior changes; cover relevant success cases, errors, and edge cases.
- For executable changes, run dotnet build for the affected project or solution according to integration impact and dotnet test for the affected test projects. Apply the efficient-validation rules above; documentation-only edits do not require a C# build.
- Use explicit solution or project paths when multiple solutions or projects exist.
- Never report a check as successful unless it was actually run.

