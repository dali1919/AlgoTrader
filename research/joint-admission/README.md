# Evidence-bound joint reconstruction admission

The opt-in runner admits an explicitly reviewed common-share research window by
reparsing retained Twelve Data and Yahoo OHLC captures, resolving dated security
identities, and joining complete profile-matched fundamental intervals. It emits
the existing `ScopeStudy.PreparedRow` contract and invokes `StudyAdmission` before
writing datasets. Historical reconstruction remains explicit throughout.

The caller supplies a separately reviewed policy SHA-256. Every capture, calendar,
fundamental interval file and documentary quotation is checked against that bound
policy. The policy's identity and event decisions are a documentary review input;
lexical checks do not discover legal continuity or certify every corporate event.
Unknown reviews, missing sources, ambiguous identities and empty cohorts fail.
No issuer-specific approval or automatic conversion of coverage into a certificate
is built into the code.

The price contract is `SplitAdjustedOHLCNoDividends`. All four fields must agree
under the existing additive tolerance `0.01 + 0.0001 * abs(primary)`. This is a new
bounded research admission, not an expansion of the native raw-close certificate.
Unqualified volume stays disabled. Unreviewed noncash events, including later
splits that would change the captured price base, fail admission. Explicitly
excluded event sessions reset technical warmup and label paths; calendar gaps are
never compressed. Ordinary cash dividends remain excluded by the existing native
price-return target. This does not certify total returns or executable prices.

Native technical features and the existing Medium/Long targets are reused:
219 warmup bars, 50 price-only coordinates, complete profile-matched fundamental ratios,
next-session open to session 63/252 close, and the unchanged 20bps cost convention.
The nine-factor exporter preserves the v2 debt policy and original snapshot evidence. Missing
fundamental decisions remain counted and excluded without imputation. Unmatured
decisions are written separately from fitting inputs.

```sh
dotnet build research/joint-admission/Runner/JointAdmission.Runner.csproj -c Release --warnaserror
dotnet run --project research/joint-admission/Tests/JointAdmission.Tests.csproj -c Release -- --result=joint-admission-tests.xml
dotnet research/joint-admission/Runner/bin/Release/net8.0/JointAdmission.Runner.dll \
  /private/reviewed-policy.json EXPECTED_POLICY_SHA256 /private/new-output
```

Outputs are `training-63.jsonl`, `training-252.jsonl`, their separate inference-only
files, and `admission.json` containing exact dataset hashes, target identities,
coverage, exclusions, maturity and unresolved candidates. Output must be new. The
registered policy and evidence stay private; the producer, contracts and tests
remain in source control.

Row admission does not establish class support in chronological training and
calibration partitions. An empty horizon-specific training file or a missing
class cannot authorize fitting. Retain the consuming study's class-support,
chronology, purge, calibration and independent-history controls. The exporter does
not fit a model, publish an investment conclusion or activate production.

The existing scope-study workflow builds this runner and executes its focused
NUnit controls, reusing the shared project builds and NuGet cache. No live data
collection or heavyweight research run is added to CI.

## Complete non-debt P8 profile

The default policy remains `joint-reconstruction-admission-v1` with
`FundamentalProfile: Corporate-Compact-v2`: nine finite ratios and a source-bound
borrowing-only v2 proof are still mandatory. P8 is a distinct opt-in contract:

```json
{
  "Id": "joint-reconstruction-admission-p8-v1",
  "FundamentalProfile": "Corporate-NonDebt-P8-v1"
}
```

All other reviewed-policy fields and identity/event/OHLC/calendar controls are
unchanged. P8 selects, in order, RevenueYoY, OperatingMargin, CfoToAssets,
Accruals, MarginChangeYoY, NetMargin, NetIncomeYoY and AssetsGrowthYoY. Every
selected value must be observed and finite. Debt is absent, never imputed or
replaced by zero, and P8 rows carry no debt-qualification claim. Mixed P8/nine
cohorts or mislabeled vector widths fail before fitting.

The native coverage runner can build P8 snapshots directly from retained sources:

```sh
dotnet research/fundamental-qualification/Runner/bin/Release/net8.0/FundamentalCoverage.Runner.dll \
  inputs.json sessions.json new-p8-intervals.jsonl Corporate-NonDebt-P8-v1
```

Canonical P8 intervals declare their profile and ordered feature names. Projection
of retained canonical nine-factor intervals is also supported by the P8 policy;
the policy hash and original interval snapshot remain bound. P8 intervals cannot
be relabeled as complete nine-factor inputs.

For a manifest of reviewed `{id, policy, sha256, symbols}` jobs, replay bounded
scopes without fitting and retain every failure:

```sh
python scripts/replay-joint-admission.py reviewed-jobs.json new-batch-output \
  --runner research/joint-admission/Runner/bin/Release/net8.0/JointAdmission.Runner.dll
dotnet research/joint-admission/Runner/bin/Release/net8.0/JointAdmission.Runner.dll \
  validate training-63.jsonl EXPECTED_DATASET_SHA256 Medium
```

Validation reuses the consuming study's schema and target guards. The batch tool
does not discover identities, approve reviews or relax source failures. Corpus
depth/diversity targets remain separate reported research conditions; a successful
row export does not establish predictive power or permission to fit.
