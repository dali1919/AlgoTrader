#!/usr/bin/env python3
"""Fail CI when any expected NUnit project discovers no tests."""
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

EXPECTED = {
    "Industrial.SmokeTests": Path("TestResults/Industrial.SmokeTests/Industrial.SmokeTests.trx"),
    "Discovery.SmokeTests": Path("TestResults/Discovery.SmokeTests/Discovery.SmokeTests.trx"),
    "DiscoveryLearning.SmokeTests": Path("TestResults/DiscoveryLearning.SmokeTests/DiscoveryLearning.SmokeTests.trx"),
    "HistoricalValidation.Tests": Path("TestResults/HistoricalValidation.Tests/HistoricalValidation.Tests.trx"),
    "Ingestion.Tests": Path("TestResults/Ingestion.Tests/Ingestion.Tests.trx"),
    "UnitTests": Path("TestResults/UnitTests/UnitTests.trx"),
    "IntegrationTests": Path("TestResults/IntegrationTests/IntegrationTests.trx"),
}

def local_name(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]

errors = []
total_tests = 0
for project, report in EXPECTED.items():
    if not report.is_file():
        errors.append(f"{project}: missing TRX report at {report}")
        continue

    try:
        root = ET.parse(report).getroot()
    except ET.ParseError as error:
        errors.append(f"{project}: invalid TRX report: {error}")
        continue

    counters = next((node for node in root.iter() if local_name(node.tag) == "Counters"), None)
    if counters is None:
        errors.append(f"{project}: TRX report has no test counters")
        continue

    total = int(counters.attrib.get("total", "0"))
    executed = int(counters.attrib.get("executed", "0"))
    total_tests += total
    if total == 0 or executed == 0:
        errors.append(f"{project}: discovered {total} tests and executed {executed}")

if errors:
    print("\n".join(f"ERROR: {error}" for error in errors), file=sys.stderr)
    raise SystemExit(1)

coverage_reports = list(Path("TestResults/UnitTests").rglob("coverage.cobertura.xml"))
if len(coverage_reports) != 1:
    errors.append(f"UnitTests: expected one Cobertura coverage report, found {len(coverage_reports)}")
else:
    try:
        coverage = ET.parse(coverage_reports[0]).getroot()
        covered = int(coverage.attrib.get("lines-covered", "0"))
        valid = int(coverage.attrib.get("lines-valid", "0"))
        if valid <= 0:
            errors.append("UnitTests: coverage report contains no instrumented lines")
        else:
            print("UnitTests line coverage: {}/{} ({:.1%}).".format(covered, valid, covered / valid))
    except (ET.ParseError, ValueError) as error:
        errors.append(f"UnitTests: invalid coverage report: {error}")

if errors:
    print("ERROR: " + "; ".join(errors), file=sys.stderr)
    raise SystemExit(1)

print(f"Verified {total_tests} NUnit tests across {len(EXPECTED)} test projects.")
