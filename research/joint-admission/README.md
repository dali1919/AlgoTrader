# Evidence-bound joint reconstruction admission

The opt-in runner admits an explicitly reviewed common-share research window by
reparsing retained Twelve Data and Yahoo OHLC captures, resolving dated security
identities, and joining the original complete-v2 fundamental intervals. It emits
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
219 warmup bars, 50 price-only coordinates, nine complete fundamental ratios,
next-session open to session 63/252 close, and the unchanged 20bps cost convention.
The exporter preserves the v2 debt policy and original snapshot evidence. Missing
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
