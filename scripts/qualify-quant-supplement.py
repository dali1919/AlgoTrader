#!/usr/bin/env python3
"""Qualify additional offline controls without promoting historical certificates."""
import argparse
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

METHODS = {
    "Compute_PersistedMonthlyRateRevision_PreservesPercentUnitsAndVintageEvidenceAsync": ("DBR-033", 2),
    "Compute_CpiIndexReferenceAndMissingMonth_UsesThirteenMonthlyLevels": ("DBR-033", 2),
    "Compute_UnsupportedQuarterlySeriesOrNonMonthlyDate_DoesNotInferMonthlyMetric": ("DBR-033", 2),
    "ReadVintagesAsync_DateOnlyAlfredEligibilityThenCapture_AppliesIndependentBoundariesAsync": ("DBR-034", 3),
    "FetchDocumentAsync_AnnotatedMultilingualHtml_PreservesTextNumbersAndRawBytesAsync": ("DBR-044", 1),
    "Select_IdenticalQuotesWithIncompatibleFinancialMetadata_RejectsBothInputOrders": ("DBR-063", 7),
    "SynchronizeAsync_GdeltAndFedFailures_ExcludeSyntheticSecretsFromReportsAndLogsAsync": ("DBR-110", 3),
    "FetchDocumentAsync_AlternatePrivateAndConfusedAuthorityForms_BlockInitialAndRedirectRequestsAsync": ("DBR-111", 11),
    "FetchDocumentAsync_AllowedRelativeRedirectThenPrivateHop_ValidatesEveryHopAsync": ("DBR-111", 1),
    "FetchDocumentAsync_AllowedRedirectLoop_StopsAfterSixRequestsAsync": ("DBR-111", 1),
    "UpsertAsync_HundredThousandRowsAndThreeReplays_MeasuresResourcesWithoutRevisionDriftAsync": ("DBR-092,DBR-097", 1),
    "ReadAsync_SteadyStateAndColdOwnerStorm_RecordsSeparateLatencyDistributionsAsync": ("DBR-095", 2),
    "InitializeAsync_LegacyAndSpecialistRiskFiles_EnableWalWithoutReducingDurabilityAsync": ("DBR-095", 2),
    "RestoreBackup_CorruptionThenHttpRestart_RetainsNativeVersionsAndDetectsTamperedBackupAsync": ("DBR-114", 1),
}


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def source_inventory(root):
    paths = set()
    for folder in ("src", "tests", "scripts", ".github/workflows"):
        for path in (root / folder).rglob("*"):
            relative = path.relative_to(root)
            if path.is_file() and not {"obj", "bin", "__pycache__"}.intersection(relative.parts) and path.suffix in {
                ".cs", ".csproj", ".json", ".py", ".yml", ".yaml"
            }:
                paths.add(path)
    paths.add(root / "docs/certification/QUANT_SUPPLEMENT_BASELINE.json")
    return {path.relative_to(root).as_posix(): sha256(path) for path in sorted(paths)}


def qualify(root, receipt, result_path):
    expected_source = receipt["SourceSha256"]
    if not expected_source or expected_source != source_inventory(root):
        raise ValueError("Source inventory changed after capture")
    baseline = json.loads((root / "docs/certification/QUANT_SUPPLEMENT_BASELINE.json").read_text())
    for name, digest in baseline["PreservedCertificatesSha256"].items():
        if sha256(root / name) != digest:
            raise ValueError("Historical certificate changed: " + name)
    tree = ET.parse(result_path)
    cases = []
    if tree.getroot().tag == "test-run":
        if tree.getroot().get("result") != "Passed":
            raise ValueError("NUnit run did not pass")
        for case in tree.iter("test-case"):
            cases.append((case.get("fullname", "").split("(")[0], case.get("fullname", ""), case.get("result", "")))
        runner = "NUnitLite; not standard SDK build/adapter/coverage evidence"
    else:
        namespace = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
        if tree.getroot().tag != "{" + namespace["t"] + "}TestRun":
            raise ValueError("Unsupported execution format")
        definitions = {}
        for test in tree.findall(".//t:UnitTest", namespace):
            method = test.find("t:TestMethod", namespace)
            if method is not None:
                identity = test.get("id")
                if not identity or identity in definitions:
                    raise ValueError("Missing or duplicate TRX definition")
                definitions[identity] = method.get("className", "").split(",")[0] + "." + method.get("name", "").split("(")[0]
        for case in tree.findall(".//t:UnitTestResult", namespace):
            identity = case.get("testId")
            if identity not in definitions:
                raise ValueError("Result has no TRX definition")
            name = definitions[identity]
            cases.append((name, identity, case.get("outcome", "")))
        counters = tree.find(".//t:Counters", namespace)
        if counters is None or int(counters.get("total", "0")) != len(cases) or counters.get("total") != counters.get("passed"):
            raise ValueError("TRX counters do not describe a fully passing run")
        runner = "dotnet test TRX; see separate build and coverage CI gates"
    if not cases or any(outcome != "Passed" for _, _, outcome in cases):
        raise ValueError("Missing, failed or skipped execution")
    methods = {}
    for method, (requirement, count) in METHODS.items():
        matches = [identity for name, identity, _ in cases if name.endswith("." + method)]
        if len(matches) != count or len(set(matches)) != len(matches):
            raise ValueError("Missing or duplicate mandatory cases: " + method)
        methods[method] = {"Requirement": requirement, "PassedCases": len(matches)}
    return {
        "SchemaVersion": 1,
        "Decision": "AdditionalOfflineControlsExecuted",
        "GlobalCertificationPromoted": False,
        "HistoricalCertificatesModified": False,
        "Runner": runner,
        "MandatoryCases": sum(value[1] for value in METHODS.values()),
        "ExecutionSha256": sha256(result_path),
        "SourceSha256": expected_source,
        "Methods": methods,
        "Scope": "Synthetic production-path controls and local resource/recovery measurements only",
        "Unresolved": [
            "DBR-033: authoritative real macro profile and corpus qualification",
            "DBR-034: actual provider intraday publication/accessibility instant",
            "DBR-044: independently annotated natural multilingual corpus and OCR/PDF quality",
            "DBR-063: independent provider product/calendar/currency/price adjudication",
            "DBR-092/095/097: deployment hardware and long-duration load/leak qualification; cold-owner storm latency remains unqualified",
            "DBR-110: outbound HttpClient diagnostics, remaining importers and deployed artifacts",
            "DBR-111: DNS resolution/address pinning and deployed egress",
            "DBR-114: full deployed host, operator and production-corpus incident qualification",
        ],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--capture-source", type=Path)
    parser.add_argument("--source-receipt", type=Path)
    parser.add_argument("--results", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    if args.capture_source:
        args.capture_source.parent.mkdir(parents=True, exist_ok=True)
        args.capture_source.write_text(json.dumps({"SourceSha256": source_inventory(root)}, indent=2) + "\n")
        return
    if not (args.source_receipt and args.results and args.output):
        parser.error("qualification requires --source-receipt, --results and --output")
    report = qualify(root, json.loads(args.source_receipt.read_text()), args.results)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, indent=2) + "\n")
    print(f"{report['Decision']}: {report['MandatoryCases']} mandatory cases; no global promotion")


if __name__ == "__main__":
    main()
