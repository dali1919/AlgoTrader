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

coverage_reports = list(Path("TestResults").rglob("coverage.cobertura.xml"))
if not coverage_reports:
    errors.append("Coverage: no Cobertura reports were produced")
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
            errors.append("Coverage: reports contain no instrumented lines")
        else:
            covered = sum(hits > 0 for hits in line_hits.values())
            valid = len(line_hits)
            coverage = covered / valid
            print("Solution line coverage: {}/{} ({:.1%}) across {} report(s).".format(
                covered, valid, coverage, len(coverage_reports)))
            project_lines = {}
            for filename, line_number in line_hits:
                normalized = filename.replace("\\\\", "/")
                parts = normalized.split("/")
                project = next((part for part in parts if part.startswith("AlgoTrader.")), "Other")
                project_lines.setdefault(project, set()).add((filename, line_number))
            for project in sorted(project_lines):
                lines = project_lines[project]
                project_covered = sum(line_hits[line] > 0 for line in lines)
                print("  {}: {}/{} ({:.1%})".format(
                    project, project_covered, len(lines), project_covered / len(lines)))
            if coverage < 0.80:
                errors.append("Coverage: {:.1%} is below the required 80.0% line coverage".format(coverage))
    except (ET.ParseError, ValueError, OSError) as error:
        errors.append(f"Coverage: invalid coverage report: {error}")

if errors:
    print("ERROR: " + "; ".join(errors), file=sys.stderr)
    raise SystemExit(1)

print(f"Verified {total_tests} NUnit tests across {len(EXPECTED)} test projects.")
