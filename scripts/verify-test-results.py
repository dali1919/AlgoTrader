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
if not coverage_reports:
    errors.append("UnitTests: no Cobertura coverage report was produced")
else:
    try:
        line_hits = {}
        for report in coverage_reports:
            root = ET.parse(report).getroot()
            for source_class in root.iter():
                if local_name(source_class.tag) != "class":
                    continue
                filename = source_class.attrib.get("filename", "")
                for line in source_class.iter():
                    if local_name(line.tag) != "line":
                        continue
                    key = (filename, line.attrib.get("number", ""))
                    hits = int(line.attrib.get("hits", "0"))
                    line_hits[key] = max(line_hits.get(key, 0), hits)

        if not line_hits:
            errors.append("UnitTests: coverage reports contain no instrumented lines")
        else:
            covered = sum(hits > 0 for hits in line_hits.values())
            valid = len(line_hits)
            print("UnitTests line coverage: {}/{} ({:.1%}) across {} report(s).".format(
                covered, valid, covered / valid, len(coverage_reports)))
    except (ET.ParseError, ValueError, OSError) as error:
        errors.append(f"UnitTests: invalid coverage report: {error}")

if errors:
    print("ERROR: " + "; ".join(errors), file=sys.stderr)
    raise SystemExit(1)

print(f"Verified {total_tests} NUnit tests across {len(EXPECTED)} test projects.")
