"""Build the scoped integrity assessment from current source and retained NUnit cases."""
from collections import Counter
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

CATALOG = "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/certification-requirements.json"
SQL_TEST = "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/IntegritySqlCertificationTests.cs"
EVIDENCE = "docs/certification/evidence/lot2"
SCOPE = [f"DBR-{n:03}" for n in [*range(1, 27), *range(65, 83)]]
SUITES = {"certification": 197, "integration": 94, "unit": 13}
# These methods had no retained per-case proof in Lot 1. Require every declared parameter here.
MINIMUM_CASES = {
    "InitializeAsync_InvalidHeader_RejectsWithoutChangingFiles": 2,
    "InitializeAsync_CorruptUnusedIndex_RejectsBeforeAnyDatabaseChanges": 3,
    "InitializeAsync_HotRollbackJournal_RecoversCommittedStateBeforeIntegrityCheck": 3,
    "Validate_InvalidMetadataOrOrphanRelationRejectsCatalog": 7,
}


def assess_requirement(requirement, observations):
    evidence = []
    complete = bool(requirement["Tests"])
    failed = False
    for test in requirement["Tests"]:
        cases = observations.get((test["Class"], test["Method"]), [])
        expected = max([MINIMUM_CASES.get(test["Method"], 1)] +
                       [p["CaseCount"] for p in test.get("Evidence", [])])
        complete = complete and len(cases) == expected
        failed = failed or any(case["Result"] != "Passed" for case in cases)
        evidence.extend(cases)
    previous = requirement["Assessment"]
    if failed:
        assessment = "Failed"
    elif requirement["Id"] == "DBR-004":
        assessment = "VerifiedOffline" if complete else "NotRun"
    elif previous in {"Gap", "Partial"}:
        # Mechanical success never supplies a missing independent financial/provenance oracle.
        assessment = previous
    else:
        assessment = "VerifiedOffline" if complete else "NotRun"
    return {"Assessment": assessment, "Evidence": evidence}


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def build_report(repository):
    repository = Path(repository)
    catalog = json.loads((repository / CATALOG).read_text())
    requirements = [row for row in catalog["Requirements"] if row["Id"] in SCOPE]
    if [row["Id"] for row in requirements] != SCOPE:
        raise ValueError("Lot 2 must cover exactly DBR-001..026 and DBR-065..082")
    observations, suites, files = {}, [], {CATALOG}
    for suite, expected in SUITES.items():
        relative = f"{EVIDENCE}/{suite}.nunit.xml"
        files.add(relative)
        root = ET.parse(repository / relative).getroot()
        cases = list(root.iter("test-case"))
        # testcasecount is discovery count, not executed count for a filtered NUnitLite run.
        if len(cases) != expected or root.get("result") != "Passed" or any(c.get("result") != "Passed" for c in cases):
            raise ValueError(f"{suite}: expected {expected} executed, passing cases without skips")
        suites.append({"File": relative, "Discovered": int(root.attrib["testcasecount"]),
                       "Executed": len(cases), "Passed": len(cases), "Runner": "NUnitLite 3.14.0 / .NET 8.0.32"})
        for case in cases:
            key = case.get("classname"), case.get("methodname")
            observations.setdefault(key, []).append({"File": relative, "Class": key[0], "Method": key[1],
                                                     "Case": case.attrib["name"], "Result": case.attrib["result"]})
    remediation_classes = {
        "DBR-006": ("InstrumentLifetimeCertificationTests", "ReferenceSourceIntegrityCertificationTests"),
        "DBR-007": ("HistoricalCatalogSelectionCertificationTests", "StoredReferenceQualificationCertificationTests"),
        "DBR-017": ("AdjustmentVintageCertificationTests", "AdjustmentVintagePersistenceCertificationTests"),
        "DBR-018": ("MarketReconciliationCertificationTests",),
        "DBR-023": ("IndependentCalendarReferenceCertificationTests",),
        "DBR-026": ("IndependentCalendarReferenceCertificationTests",),
        "DBR-070": ("RecoveryCorpusCertificationTests", "RecoveryReopenCertificationTests"),
        "DBR-074": ("RecoveryReopenCertificationTests",),
    }
    class_names = {name for names in remediation_classes.values() for name in names}
    engineering_cases = [case for (class_name, _), cases in observations.items()
                         if class_name and class_name.split(".")[-1] in class_names for case in cases]
    if len(engineering_cases) != 112:
        raise ValueError("All 112 remediation acceptance cases must pass")
    oracle_path = f"{EVIDENCE}/remediation/financial-oracle.json"
    financial_oracle = json.loads((repository / oracle_path).read_text())
    if not financial_oracle["Accepted"] or financial_oracle["Executed"] != 6 or any(
            sha256(repository / path) != expected for path, expected in financial_oracle["SourceHashes"].items()):
        raise ValueError("Financial return oracle is stale or did not pass")
    files.add(oracle_path)
    files.update(financial_oracle["SourceHashes"])
    reopen_path = f"{EVIDENCE}/remediation/recovery-reopen.json"
    reopen = json.loads((repository / reopen_path).read_text())
    reopen_source = "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/RecoveryReopenCertificationTests.cs"
    if not reopen["Accepted"] or reopen["ProductionPersistenceInitializations"] != 2 or reopen["RawCapturesVerified"] != 4 or not reopen["CorruptOriginalPreserved"] or sha256(repository / reopen_source) != reopen["SourceSha256"]:
        raise ValueError("Production persistence reopen evidence is stale or did not pass")
    files.update({reopen_path, reopen_source})
    qualification_path = f"{EVIDENCE}/remediation/qualification-contracts.json"
    qualification = json.loads((repository / qualification_path).read_text())
    expected_controls = {"DBR-006", "DBR-007", "DBR-015", "DBR-016", "DBR-017", "DBR-018", "DBR-023", "DBR-026", "DBR-070", "DBR-074"}
    if not qualification["Accepted"] or qualification["Executed"] != 24 or set(qualification["Contracts"]) != expected_controls or qualification["OperationalReleaseAuthorized"] is not False or any(
            sha256(repository / path) != expected for path, expected in qualification["SourceHashes"].items()):
        raise ValueError("The ten qualification controls require current, passing, explicitly non-operational proof")
    files.add(qualification_path)
    files.update(qualification["SourceHashes"])
    next_actions = {
        "DBR-006": "Retain independent listing/delisting and ticker-reuse histories for configured instruments and compare dated resolution.",
        "DBR-007": "Extend the independently referenced TWTR/ACGL November 2022 transition to complete dated membership histories for the intended universe.",
        "DBR-015": "Retain independent split events and provider price captures; compare adjusted economic returns against the independent reference.",
        "DBR-016": "Declare dividend/reinvestment/FX conventions, retain independent cash flows and prices, and compare within reviewed tolerances.",
        "DBR-017": "Retain provider adjustment-factor publication/capture vintages and qualify strict historical eligibility on real actions.",
        "DBR-018": "Configure reviewed per-asset PriceReconciliation tolerances and retain independent aligned numeric price references and discrepancy dispositions.",
        "DBR-023": "Extend NYSE core 2025/2026 (including the January 9 exceptional closure) to every required venue/year and historical source revision.",
        "DBR-026": "Qualify complete calendar source publications, revisions and capture dates for every configured research window.",
        "DBR-070": "Declare the deployed database/content inventory and approved RPO/RTO; drill a representative corpus with application startup and immutable-input verification.",
        "DBR-074": "Supply the actual preserved incident package, available workload/host/storage evidence or explicit unavailable reasons, unresolved-cause tracking and a verified recovery receipt.",
    }
    rows = []
    gaps = {g["RequirementId"]: g for g in json.loads((repository / "docs/certification/LOT1_GAPS.json").read_text())["Gaps"]}
    files.add("docs/certification/LOT1_GAPS.json")
    for requirement in requirements:
        files.update(requirement["SourcePaths"])
        files.update(t["File"] for t in requirement["Tests"])
        result = assess_requirement(requirement, observations)
        if requirement["Id"] in remediation_classes:
            result["Assessment"] = "Partial"
            additional = [case for case in engineering_cases if case["Class"].split(".")[-1] in remediation_classes[requirement["Id"]]]
            result["Evidence"].extend(additional)
        if requirement["Id"] in {"DBR-015", "DBR-016"}:
            result["Assessment"] = "Partial"
        verified = result["Assessment"] == "VerifiedOffline"
        gap = gaps.get(requirement["Id"], {})
        rows.append({"Id": requirement["Id"], "Campaign": requirement["Campaign"],
                     "Priority": requirement["Priority"], "Requirement": requirement["Requirement"],
                     "ImplementationStatus": "ImplementedAndTested" if requirement["Id"] in expected_controls else "RetainedOfflineImplementation",
                     "QualificationContract": qualification["Contracts"].get(requirement["Id"]),
                     "Oracle": requirement["Then"], "Lot1Assessment": requirement["Assessment"],
                     **result, "Scope": "NYSECore2025WithExceptionalClosureAndAnnounced2026Only" if requirement["Id"] in {"DBR-023", "DBR-026"}
                     else "SyntheticProductionPersistenceRecoveryAndReopen" if requirement["Id"] == "DBR-070" else "SyntheticOfflineContract", "ReleaseBlocking": not verified,
                     "OwnerRole": None if verified else gap.get("OwnerRole"),
                     "NextAction": "Retain evidence and rerun on relevant changes." if verified else next_actions.get(requirement["Id"], requirement["NextAction"]),
                     "ClosureCriteria": None if verified else gap.get("ClosureCriteria"),
                     "HistoricalLot1GapId": gap.get("Id"),
                     "Disposition": "ClosedInLot2" if verified and requirement["Assessment"] != "VerifiedOffline" else
                                    "StillOpen" if not verified else "RetainedOfflineVerification"})
    files.update({
        ".github/workflows/ci.yml", "docs/certification/LOT2_QUALIFICATION.md",
        "src/AlgoTrader.Domain/ReferenceSourceVintage.cs", "src/AlgoTrader.Domain/ReferenceSourceIntegrity.cs",
        "src/AlgoTrader.Domain/InstrumentCatalogSnapshot.cs", "src/AlgoTrader.Domain/TradingCalendarSnapshot.cs",
        "src/AlgoTrader.Domain/TradingCalendarIntegrity.cs", "src/AlgoTrader.Persistence.Risk.Sqlite/SqliteTradingCalendarStore.cs",
        "src/AlgoTrader.MarketData/HistoricalMarketAssetResolver.cs", "src/AlgoTrader.MarketData/MarketCoverageEvaluator.cs",
        "src/AlgoTrader.Hosting.Contracts/StoredDiscoveryTrainRequest.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/StoredReferenceQualificationCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/ReferenceSourceIntegrityCertificationTests.cs",
        "src/AlgoTrader.Domain/InstrumentDefinition.cs", "src/AlgoTrader.Domain/MarketAdjustmentVintage.cs",
        "src/AlgoTrader.Domain/NativeMarketObservation.cs", "src/AlgoTrader.Application/MarketBarInput.cs",
        "src/AlgoTrader.MarketData/CatalogMarketHistoryRequests.cs",
        "src/AlgoTrader.Persistence.Risk.Sqlite/AdoMarketBarRepository.cs",
        "src/AlgoTrader.Persistence.Risk.Sqlite/SqliteMarketObservationReader.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/InstrumentLifetimeCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/HistoricalCatalogSelectionCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/AdjustmentVintageCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/AdjustmentVintagePersistenceCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/sp500-2022-twitter-transition-reference.json",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/nyse-2025-reference.json",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/nyse-2025-snapshot.json",
        "docs/certification/LOT2_REMEDIATION.md",
        "scripts/sqlite_recovery.py", "scripts/manage-sqlite-recovery.py", "scripts/test-recovery-drill.py",
        "scripts/tests/test_sqlite_recovery.py", "scripts/tests/test_historical_source_bindings.py",
        "scripts/certification_catalog.py",
        "tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj",
        "src/AlgoTrader.Research.Endpoints/Controllers/DiscoveryController.cs",
        "src/AlgoTrader.Research.Runtime/DiscoveryOrchestrator.cs", "src/AlgoTrader.Hosting.Contracts/StoredMarketInputSnapshot.cs",
        "src/AlgoTrader.Application/MarketDataAsset.cs", "src/AlgoTrader.Domain/MarketPriceReconciliationPolicy.cs",
        "src/AlgoTrader.Hosting.Contracts/DataHubAssetOptions.cs", "src/AlgoTrader.Research.Runtime/MarketPriceReconciliation.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/MarketReconciliationCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/IndependentCalendarReferenceCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/RecoveryCorpusCertificationTests.cs",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/nyse-2026-reference.json",
        "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/nyse-2026-snapshot.json",
        f"{EVIDENCE}/lot1-source-history.json",
        f"{EVIDENCE}/baseline-src/src/AlgoTrader.Research.Runtime/StoredMarketRevisionSelector.cs",
        SQL_TEST, "scripts/lot2_certification.py", "scripts/verify-lot2-certification.py",
                  "scripts/tests/test_lot2_certification.py",
                  f"{EVIDENCE}/policy-red.log", f"{EVIDENCE}/python-green.log"})
    history = json.loads((repository / EVIDENCE / "lot1-source-history.json").read_text())
    files.update(history["SourceArchives"])
    files.update(history["SourceArchives"].values())
    files.update(history.get("TestArchives", {}))
    files.update(history.get("TestArchives", {}).values())
    files.update(str(path.relative_to(repository)) for path in (repository / EVIDENCE / "remediation").glob("*") if path.is_file())
    drill = json.loads((repository / EVIDENCE / "remediation/recovery-drill.json").read_text())
    if not drill["Recovery"]["Accepted"] or any(sha256(repository / path) != expected for path, expected in drill["SourceHashes"].items()):
        raise ValueError("Recovery drill is stale or did not pass")
    sql_cases = [case for (class_name, _), cases in observations.items()
                 if class_name == "AlgoTrader.Tests.DataCertification.Tests.IntegritySqlCertificationTests" for case in cases]
    if len(sql_cases) != 13:
        raise ValueError("All thirteen independent SQL/backup cases are required")
    counts = dict(sorted(Counter(row["Assessment"] for row in rows).items()))
    blockers = [row["Id"] for row in rows if row["ReleaseBlocking"]]
    return {"SchemaVersion": 1, "BaselineCommit": "dfde5963352261094e062d8df61c18b10ece3a9e",
            "Campaigns": ["A", "B", "C", "H", "I"], "RequirementCount": len(rows),
            "Verdict": "NotCertified" if blockers else "OfflineContractsVerified",
            "FullDataBacktestReady": False, "AssessmentCounts": counts,
            "P0Blockers": blockers, "ExecutedTestCases": sum(s["Executed"] for s in suites),
            "Suites": suites, "IndependentSqlCases": sql_cases, "EngineeringCases": engineering_cases,
            "RemainingControlsImplemented": sorted(expected_controls), "QualificationContracts": qualification,
            "RecoveryDrill": drill, "RecoveryReopen": reopen, "FinancialReferenceOracle": financial_oracle,
            "Requirements": rows, "FileHashes": {path: sha256(repository / path) for path in sorted(files)},
            "Limits": ["No production financial corpus or independent corporate-action history was supplied; the retained NYSE 2026 reference is an announced schedule only.",
                       "Recovery tooling and a production-schema fixture drill qualify hashes, logical contents and declared fixture budgets; deployed corpus completeness, production SLOs and full host-service restart remain unqualified; production persistence startup and native rereads are qualified on fixtures.",
                       "Corruption tests prove rejection/recovery boundaries, not the root cause of a real disk incident.",
                       "Fresh scoped results supplement the immutable Lot 1 baseline; partial external-truth requirements remain open.",
                       "Passing test cases are not the same as passing requirements; all 44 P0 requirements must be qualified."]}


def render_report(report):
    lines = ["# Lot 2 — Integrity and financial consistency certification", "",
             f"Verdict: **{report['Verdict']}**. Full Data Backtest-Ready certification remains blocked.", "",
             "Scope: campaigns A, B, C, H and I; DBR-001–026 and DBR-065–082 (44 P0 requirements).",
             f"Baseline: `{report['BaselineCommit']}` (merged PR #32); remediation changes provider reconciliation and rejects ambiguous equal-capture revisions.", "",
             f"Executed: **{report['ExecutedTestCases']} passing NUnit cases**, including 13 new independent SQL/backup cases; no failures or skips.",
             "These include broader fixture regressions; passing case counts do not equal independently qualified requirements.", "",
             "| Assessment | Requirements |", "|---|---:|"]
    lines.extend(f"| {key} | {value} |" for key, value in report["AssessmentCounts"].items())
    lines += ["", "DBR-004, DBR-068 and DBR-069 now have retained per-case proof and are closed for their offline acceptance scope.",
              "The Lot 1 assessment and its historical gap register are preserved; current Lot 2 dispositions are in LOT2_INTEGRITY.json.", "",
              "## Engineering remediation", "",
              "112 additional NUnit acceptance cases cover dated catalog/lifetimes, factor vintages, provider reconciliation, NYSE 2025/2026 references and production persistence recovery/reopen. Six additional Python oracle tests cover split/dividend/reinvestment/FX arithmetic and source eligibility.",
              "The operational recovery drill restored four domains, 166 tables and 73 rows plus external content with all byte/schema/content hashes, integrity checks and foreign keys verified. Its RPO/RTO budgets apply to the synthetic drill, not a production SLO.",
              "DBR-018 remains partial pending independent numeric financial evidence. DBR-023/026 are partially qualified for NYSE core 2025/2026 only. DBR-070 now includes two production persistence initializations, native market/macro and four raw-capture rereads after restore; deployed-corpus and full host-service qualification remain open. See LOT2_REMEDIATION.md for configuration and operation.", "",
              "## Independent SQL and negative controls", "",
              "- Three asset fixtures (SPY, QQQ, EWJ) retain one canonical row and ordered adjusted revisions 50/49/50, raw close 100; replay adds no revision.",
              "- A forced second journal-insert failure leaves neither the earlier peer canonical row nor its journal entry.",
              "- Direct updates to retained hashes and capture timestamps are rejected by SQLite guards.",
              "- Deliberately bypassed repository validation demonstrates that the independent financial SQL detects invalid high, low and volume even when integrity_check passes.",
              "- All four specialist domains restore a committed WAL snapshot without uncommitted probe rows; migration counts match, full integrity_check returns only ok and foreign_key_check returns no row.",
              "- Existing tests independently exercise catalog FK/overlap constraints, source checksum tampering, corrupt headers/indexes, hot-journal recovery, concurrent writes and replay counters.", "",
              "The injected invalid rows are negative oracle controls in disposable fixtures, not observed production incidents.", "",
              "All ten remaining controls are implemented and tested; LOT2_QUALIFICATION.md describes the executable, hash-bound operational evidence gate. Implementation completion does not replace the missing operational evidence.", "",
              "## Remaining release blockers", "", "| Requirement | Owner | Required evidence/action |", "|---|---|---|"]
    for row in report["Requirements"]:
        if row["ReleaseBlocking"]:
            action = row["NextAction"].replace("|", "\\|")
            owner = str(row["OwnerRole"]).replace("|", "\\|")
            lines.append(f"| {row['Id']} — {row['Requirement']} | {owner} | {action} |")
    lines += ["", "## Evidence and reproduction", "",
              "LOT2_INTEGRITY.json binds every mapped method/parameter case, the source/test hashes and the three fresh NUnit XML files under evidence/lot2/.",
              "304 cases = 197 certification + 94 selected integration + 13 selected unit cases. Filtered discovery totals are recorded separately.",
              "The retained run used NUnitLite; affected adapter executions also ran locally. Normal solution builds, adapter regressions and both coverage gates run in CI.", "",
              "```sh", "python3 -m unittest discover -s scripts/tests -v", "python3 scripts/verify-data-certification.py",
              "python3 scripts/verify-lot2-certification.py --check",
              "dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj --configuration Release",
              "```", "", "Regenerate the report with `python3 scripts/verify-lot2-certification.py` after explicitly rerunning and retaining evidence.",
              "CI checks that committed reports reproduce exactly; it also reruns the normal unit/integration/certification suites with the existing 80% coverage gates.", "",
              "## Qualification limits", ""]
    lines.extend("- " + limit for limit in report["Limits"])
    return "\n".join(lines) + "\n"
