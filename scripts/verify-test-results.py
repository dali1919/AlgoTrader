#!/usr/bin/env python3
"""Fail CI when any expected NUnit project discovers no tests."""
from pathlib import Path
import os
import re
import subprocess
import sys
import xml.etree.ElementTree as ET
from coverage_report import merge_production_coverage, file_coverage

EXPECTED = {
    "Technical.ML.Tests": Path("TestResults/Technical.ML.Tests/Technical.ML.Tests.trx"),
    "Industrial.SmokeTests": Path("TestResults/Industrial.SmokeTests/Industrial.SmokeTests.trx"),
    "Discovery.SmokeTests": Path("TestResults/Discovery.SmokeTests/Discovery.SmokeTests.trx"),
    "DiscoveryLearning.SmokeTests": Path("TestResults/DiscoveryLearning.SmokeTests/DiscoveryLearning.SmokeTests.trx"),
    "HistoricalValidation.Tests": Path("TestResults/HistoricalValidation.Tests/HistoricalValidation.Tests.trx"),
    "DocumentProcessing.Tests": Path("TestResults/DocumentProcessing.Tests/DocumentProcessing.Tests.trx"),
    "Ingestion.Tests": Path("TestResults/Ingestion.Tests/Ingestion.Tests.trx"),
    "UnitTests": Path("TestResults/UnitTests/UnitTests.trx"),
    "IntegrationTests": Path("TestResults/IntegrationTests/IntegrationTests.trx"),
    "DataCertification": Path("TestResults/DataCertification/DataCertification.trx"),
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
        line_hits = merge_production_coverage(coverage_reports, Path.cwd())

        if not line_hits:
            errors.append("Coverage: reports contain no instrumented lines")
        else:
            covered = sum(hits > 0 for hits in line_hits.values())
            valid = len(line_hits)
            coverage = covered / valid
            print("Solution line coverage: {}/{} ({:.1%}) across {} report(s).".format(
                covered, valid, coverage, len(coverage_reports)))
            if coverage < 0.80:
                errors.append("Coverage: production C# line coverage is below 80.0%")
            print("Largest remaining coverage gaps:")
            for path, (file_covered, file_total) in sorted(
                    file_coverage(line_hits).items(), key=lambda item: item[1][1] - item[1][0],
                    reverse=True)[:20]:
                print("  {}: {}/{} ({:.1%})".format(path, file_covered, file_total,
                                                   file_covered / file_total))
            project_lines = {}
            for filename, line_number in line_hits:
                normalized = filename.replace(chr(92), "/")
                parts = normalized.split("/")
                project = next((part for part in parts if part.startswith("AlgoTrader.")), "Other")
                project_lines.setdefault(project, set()).add((filename, line_number))
            for project in sorted(project_lines):
                lines = project_lines[project]
                project_covered = sum(line_hits[line] > 0 for line in lines)
                print("  {}: {}/{} ({:.1%})".format(
                    project, project_covered, len(lines), project_covered / len(lines)))
            base_ref = os.environ.get("ALGOTRADER_COVERAGE_BASE_REF") or os.environ.get("GITHUB_BASE_REF")
            if not base_ref and os.environ.get("GITHUB_ACTIONS") == "true":
                errors.append("Coverage: a coverage base reference is required in GitHub Actions")
            if base_ref:
                subprocess.run(
                    ["git", "fetch", "--no-tags", "--depth=1", "origin", base_ref],
                    check=True,
                    stdout=subprocess.DEVNULL)
                base = "FETCH_HEAD"
                diff = subprocess.run(
                    ["git", "diff", "--no-renames", "--unified=0", "--diff-filter=AM", base + "...HEAD", "--", "src"],
                    check=True,
                    capture_output=True,
                    text=True).stdout
                changed_lines = {}
                current_path = None
                next_line = None
                for diff_line in diff.splitlines():
                    if diff_line.startswith("diff --git "):
                        current_path = None
                        next_line = None
                    elif diff_line.startswith("+++ b/"):
                        current_path = diff_line[6:]
                        if not current_path.endswith(".cs"):
                            current_path = None
                    elif diff_line.startswith("@@ "):
                        match = re.search(r"\+(\d+)(?:,\d+)?", diff_line)
                        next_line = int(match.group(1)) if match and current_path else None
                    elif current_path and next_line is not None:
                        if diff_line.startswith("+") and not diff_line.startswith("+++"):
                            changed_lines.setdefault(current_path, set()).add(next_line)
                            next_line += 1
                        elif diff_line.startswith(" "):
                            next_line += 1

                def source_path(filename):
                    normalized = filename.replace(chr(92), "/")
                    marker = normalized.rfind("src/")
                    return normalized[marker:] if marker >= 0 else normalized.lstrip("./")

                covered_changed = 0
                instrumented_changed = 0
                changed_by_file = {}
                for path, numbers in changed_lines.items():
                    file_covered = 0
                    file_instrumented = 0
                    for number in numbers:
                        hits = line_hits.get((path, str(number)))
                        if hits is None:
                            suffix_matches = [
                                value for (filename, line_number), value in line_hits.items()
                                if line_number == str(number) and source_path(filename) == path
                            ]
                            if not suffix_matches:
                                continue
                            hits = max(suffix_matches)
                        instrumented_changed += 1
                        file_instrumented += 1
                        if hits > 0:
                            covered_changed += 1
                            file_covered += 1
                    if file_instrumented:
                        changed_by_file[path] = (file_covered, file_instrumented)

                has_changed_production = re.search(r"^\+\+\+ b/src/.+\.cs$", diff, re.MULTILINE) is not None
                if not has_changed_production:
                    print("Changed C# line coverage: not applicable (no added or modified production C# files).")
                elif instrumented_changed == 0:
                    errors.append("Coverage: no changed C# source lines were instrumented")
                else:
                    changed_coverage = covered_changed / instrumented_changed
                    print("Changed C# line coverage: {}/{} ({:.1%}); required: 80.0%.".format(
                        covered_changed, instrumented_changed, changed_coverage))
                    for path, (file_covered, file_instrumented) in sorted(changed_by_file.items()):
                        print("  {}: {}/{} ({:.1%})".format(
                            path, file_covered, file_instrumented, file_covered / file_instrumented))
                    if changed_coverage < 0.80:
                        errors.append("Coverage: changed C# source line coverage is below 80.0%")
    except (ET.ParseError, ValueError, OSError) as error:
        errors.append(f"Coverage: invalid coverage report: {error}")

if errors:
    print("ERROR: " + "; ".join(errors), file=sys.stderr)
    raise SystemExit(1)

print(f"Verified {total_tests} NUnit tests across {len(EXPECTED)} test projects.")


