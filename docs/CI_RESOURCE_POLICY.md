# CI resource policy

## Execution and storage

Automatic validation runs on pull requests and pushes to `master`, not on feature-branch pushes. A feature commit with an open PR therefore has one validation event rather than duplicate push/PR events. Direct master changes and merge results remain validated. Every workflow also supports manual dispatch. Existing narrow path filters on the two legacy learning workflows remain in place; the main acceptance/coverage workflow has no path filter or conditional job skip.

Concurrency groups include workflow, event and ref. New commits cancel superseded runs without allowing a feature branch to cancel master or another PR. Jobs have explicit 20–45 minute limits (30 minutes for main acceptance, 25 for Windows). A timeout is a failure, not a successful skipped check.

NuGet download caches are shared by operating system and dependency-manifest hash. Pull requests restore caches but only successful master push jobs save them, preventing large per-PR cache copies. Binaries, scientific models and datasets are never cached. Python installers cache dependency downloads and still execute the existing installation commands.

Routine main CI artifacts expire after 7 days; certification and research artifacts expire after at most 14 days. Export any evidence needed for longer retention before expiration. This changes future uploads only: it does not delete existing artifacts, alter account budgets, or change repository-wide retention settings. Historical incurred charges are not reversed.

## Acceptance remains blocking

All 18 workflow names and existing job identifiers are retained. All 118 original shell/run steps are preserved, including Debug/Release builds, Windows certification, research controls, discovery checks and financial/integrity gates. The global and changed-production-source 80% coverage gates and their implementation are unchanged. No required test is replaced by a successful placeholder. Some acceptance workflows still overlap the full suite; removing those needs an explicit dependency/check migration, not simply disabling workflows.

The GitHub integration could not read branch protection (403). Existing check identities are therefore preserved instead of assuming they are unused. The seven resource-policy regression controls run in main CI using `.github/requirements-ci.txt` and `.github/tests`.

## Verification and savings

Before the change, commit `885b2fcbf937d823b8c4c5a41b2570f17adbb6f9` triggered 29 workflow runs: 16 PR runs and 13 feature-push runs. For that same relevant-change pattern, restricting feature validation to the PR removes 13/29 executions (about 45%), before cache and cancellation effects. This is an execution-count comparison, not a promise of equal savings in billed minutes or euros. Master merge validation is intentionally retained. An edit to all workflow files can activate both legacy path-filtered jobs, so this CI-policy PR itself is not a representative steady-state measurement.

Local TDD: the first five policy controls failed before implementation; all passed after it. The sixth control failed before restricting NuGet cache saves to master and passed afterward. All YAML files parse; every original run step is preserved byte-for-byte; existing Linux shell scripts pass `bash -n`. GitHub validates runner-specific execution. Production source is unchanged, so no additional local .NET suite is claimed for this workflow-only patch.

The initial GitHub run caught the stale `ci.yml` hash in the derived Lot 2 integrity report. Only that current source hash is refreshed; the retained executions, historical evidence, assessments and certification verdict are unchanged. A seventh regression control rejects an outdated workflow binding. No integrity verification is bypassed.

For future changes: validate locally, batch related corrections into one push, wait for the current run, and retry only failed jobs when justified. Compare actual job durations and artifact sizes over subsequent runs before claiming monetary savings. Avoid adding redundant full-solution builds or new expensive research workflows.
