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
SUITES = {"certification": 85, "integration": 94, "unit": 13}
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
    rows = []
    gaps = {g["RequirementId"]: g for g in json.loads((repository / "docs/certification/LOT1_GAPS.json").read_text())["Gaps"]}
    files.add("docs/certification/LOT1_GAPS.json")
    for requirement in requirements:
        files.update(requirement["SourcePaths"])
        files.update(t["File"] for t in requirement["Tests"])
        result = assess_requirement(requirement, observations)
        verified = result["Assessment"] == "VerifiedOffline"
        gap = gaps.get(requirement["Id"], {})
        rows.append({"Id": requirement["Id"], "Campaign": requirement["Campaign"],
                     "Priority": requirement["Priority"], "Requirement": requirement["Requirement"],
                     "Oracle": requirement["Then"], "Lot1Assessment": requirement["Assessment"],
                     **result, "Scope": "SyntheticOfflineContract", "ReleaseBlocking": not verified,
                     "OwnerRole": None if verified else gap.get("OwnerRole"),
                     "NextAction": "Retain evidence and rerun on relevant changes." if verified else requirement["NextAction"],
                     "ClosureCriteria": None if verified else gap.get("ClosureCriteria"),
                     "HistoricalLot1GapId": gap.get("Id"),
                     "Disposition": "ClosedInLot2" if verified and requirement["Assessment"] == "NotRun" else
                                    "StillOpen" if not verified else "RetainedOfflineVerification"})
    files.update({SQL_TEST, "scripts/lot2_certification.py", "scripts/verify-lot2-certification.py",
                  "scripts/tests/test_lot2_certification.py",
                  f"{EVIDENCE}/policy-red.log", f"{EVIDENCE}/python-green.log"})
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
            "Suites": suites, "IndependentSqlCases": sql_cases,
            "Requirements": rows, "FileHashes": {path: sha256(repository / path) for path in sorted(files)},
            "Limits": ["No production financial corpus, independent corporate-action history or exchange publication was supplied.",
                       "Backup cases qualify committed SQLite WAL snapshots and migration counts, not RPO/RTO or a complete research corpus.",
                       "Corruption tests prove rejection/recovery boundaries, not the root cause of a real disk incident.",
                       "Fresh scoped results supplement the immutable Lot 1 baseline; partial external-truth requirements remain open.",
                       "Passing test cases are not the same as passing requirements; all 44 P0 requirements must be qualified."]}


def render_report(report):
    lines = ["# Lot 2 — Integrity and financial consistency certification", "",
             f"Verdict: **{report['Verdict']}**. Full Data Backtest-Ready certification remains blocked.", "",
             "Scope: campaigns A, B, C, H and I; DBR-001–026 and DBR-065–082 (44 P0 requirements).",
             f"Baseline: `{report['BaselineCommit']}` (merged PR #32). Production behavior is unchanged.", "",
             f"Executed: **{report['ExecutedTestCases']} passing NUnit cases**, including 13 new independent SQL/backup cases; no failures or skips.",
             "These include broader fixture regressions; they are not 192 independent requirements.", "",
             "| Assessment | Requirements |", "|---|---:|"]
    lines.extend(f"| {key} | {value} |" for key, value in report["AssessmentCounts"].items())
    lines += ["", "DBR-068 and DBR-069 now have retained per-case proof and are closed for their offline acceptance scope.",
              "The Lot 1 assessment and its historical gap register are preserved; current Lot 2 dispositions are in LOT2_INTEGRITY.json.", "",
              "## Independent SQL and negative controls", "",
              "- Three asset fixtures (SPY, QQQ, EWJ) retain one canonical row and ordered adjusted revisions 50/49/50, raw close 100; replay adds no revision.",
              "- A forced second journal-insert failure leaves neither the earlier peer canonical row nor its journal entry.",
              "- Direct updates to retained hashes and capture timestamps are rejected by SQLite guards.",
              "- Deliberately bypassed repository validation demonstrates that the independent financial SQL detects invalid high, low and volume even when integrity_check passes.",
              "- All four specialist domains restore a committed WAL snapshot without uncommitted probe rows; migration counts match, full integrity_check returns only ok and foreign_key_check returns no row.",
              "- Existing tests independently exercise catalog FK/overlap constraints, source checksum tampering, corrupt headers/indexes, hot-journal recovery, concurrent writes and replay counters.", "",
              "The injected invalid rows are negative oracle controls in disposable fixtures, not observed production incidents.", "",
              "## Remaining release blockers", "", "| Requirement | Owner | Required evidence/action |", "|---|---|---|"]
    for row in report["Requirements"]:
        if row["ReleaseBlocking"]:
            action = row["NextAction"].replace("|", "\\|")
            owner = str(row["OwnerRole"]).replace("|", "\\|")
            lines.append(f"| {row['Id']} — {row['Requirement']} | {owner} | {action} |")
    lines += ["", "## Evidence and reproduction", "",
              "LOT2_INTEGRITY.json binds every mapped method/parameter case, the source/test hashes and the three fresh NUnit XML files under evidence/lot2/.",
              "192 cases = 85 certification + 94 selected integration + 13 selected unit cases. Filtered discovery totals are recorded separately.",
              "Local execution used NUnitLite because the local VSTest host cannot initialize its process diagnostics; normal adapter execution and coverage gates run in CI.", "",
              "```sh", "python3 -m unittest discover -s scripts/tests -v", "python3 scripts/verify-data-certification.py",
              "python3 scripts/verify-lot2-certification.py --check",
              "dotnet test tests/Certification/AlgoTrader.Tests.DataCertification/AlgoTrader.Tests.DataCertification.csproj --configuration Release",
              "```", "", "Regenerate the report with `python3 scripts/verify-lot2-certification.py` after explicitly rerunning and retaining evidence.",
              "CI checks that committed reports reproduce exactly; it also reruns the normal unit/integration/certification suites with the existing 80% coverage gates.", "",
              "## Qualification limits", ""]
    lines.extend("- " + limit for limit in report["Limits"])
    return "\n".join(lines) + "\n"
