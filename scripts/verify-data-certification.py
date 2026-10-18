#!/usr/bin/env python3
"""Validate Lot 1 specifications and export their assessment and follow-up register."""
from collections import Counter
import csv
import json
from pathlib import Path
import sys

from certification_catalog import validate_catalog


def export_assessment(repository, catalog):
    directory = repository / "docs/certification"
    rows = catalog["Requirements"]
    roles = {
        "A": "Quant data engineer", "B": "Quant researcher", "C": "Market data engineer",
        "D": "Macro data engineer", "E": "Document data engineer", "F": "Quant researcher",
        "G": "Market data engineer", "H": "Persistence engineer / QA", "I": "Data pipeline engineer",
        "J": "API engineer / QA", "K": "Performance engineer", "L": "Quant research engineer",
        "M": "Operations / security engineer", "N": "Quant researcher / BA",
    }
    gaps = [{
        "Id": row["GapIds"][0], "RequirementId": row["Id"], "Priority": row["Priority"],
        "FindingType": {"Partial": "IncompleteQualification", "NotRun": "UnexecutedMappedAcceptance",
                        "Gap": "MissingQualifyingEvidence"}[row["Assessment"]],
        "Title": row["Requirement"], "ObservedAssessment": row["Assessment"],
        "Rationale": row["Rationale"], "OwnerRole": roles[row["Campaign"]],
        "FollowUpLot": row["FollowUpLot"], "NextAction": row["NextAction"],
        "ClosureCriteria": row["Then"], "SourcePaths": row["SourcePaths"],
        "CandidateTests": [test["File"] + "::" + test["Method"] for test in row["Tests"]],
        "ReleaseBlocking": row["Priority"] == "P0", "Status": "Open",
    } for row in rows if row["Assessment"] != "VerifiedOffline"]
    (directory / "LOT1_GAPS.json").write_text(json.dumps({"Gaps": gaps}, indent=2) + "\n")
    with (directory / "LOT1_TRACEABILITY.csv").open("w", newline="") as output:
        writer = csv.writer(output, lineterminator="\n")
        writer.writerow(["Id", "Campaign", "Priority", "Requirement", "Given", "When", "Then",
                         "Assessment", "Scope", "SourcePaths", "TestMethods", "ExecutionEvidence",
                         "GapIds", "Rationale", "NextAction", "FollowUpLot"])
        for row in rows:
            writer.writerow([row["Id"], row["Campaign"], row["Priority"], row["Requirement"],
                             row["Given"], row["When"], row["Then"], row["Assessment"], row["Scope"],
                             ";".join(row["SourcePaths"]),
                             ";".join(test["File"] + "::" + test["Method"] for test in row["Tests"]),
                             ";".join(sorted({proof["File"] for test in row["Tests"] for proof in test["Evidence"]})),
                             ";".join(row["GapIds"]), row["Rationale"], row["NextAction"], row["FollowUpLot"]])
    lines = ["# Lot 1 requirement assessment", "", "Generated from the canonical JSON specification. "
             "VerifiedOffline means only the stated synthetic/offline oracle; it is not an independent financial certificate.",
             "", "| Campaign | Requirements | Verified offline | Partial | Not run in retained case evidence | Qualification gap |",
             "| --- | ---: | ---: | ---: | ---: | ---: |"]
    for campaign in "ABCDEFGHIJKLMN":
        group = [row for row in rows if row["Campaign"] == campaign]
        states = Counter(row["Assessment"] for row in group)
        lines.append(f"| {campaign} | {len(group)} | {states['VerifiedOffline']} | {states['Partial']} | "
                     f"{states['NotRun']} | {states['Gap']} |")
    lines += ["", "## Requirement-to-test matrix", "", "| ID | Requirement | Assessment | Tests | Follow-up |",
              "| --- | --- | --- | --- | --- |"]
    for row in rows:
        tests = "; ".join(test["Class"].split(".")[-1] + "." + test["Method"] for test in row["Tests"]) or "No qualifying test bound"
        lines.append(f"| {row['Id']} | {row['Requirement']} | {row['Assessment']} | {tests} | "
                     + ("; ".join(row["GapIds"]) or "None for this offline contract") + " |")
    (directory / "LOT1_TRACEABILITY.md").write_text("\n".join(lines) + "\n")
    return gaps


def main():
    repository = Path(__file__).resolve().parents[1]
    path = repository / "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/certification-requirements.json"
    catalog = json.loads(path.read_text())
    errors = validate_catalog(catalog, repository)
    if errors:
        print("\n".join("ERROR: " + error for error in errors), file=sys.stderr)
        return 1
    gaps = export_assessment(repository, catalog)
    print(json.dumps({"requirements": len(catalog["Requirements"]),
                      "assessment": dict(Counter(row["Assessment"] for row in catalog["Requirements"])),
                      "openFollowups": len(gaps), "p0ReleaseBlockers": sum(gap["ReleaseBlocking"] for gap in gaps),
                      "lot1DefinitionAndAudit": "Complete", "dataBacktestReady": False}))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
