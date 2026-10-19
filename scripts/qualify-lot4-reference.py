#!/usr/bin/env python3
"""Bind an operational scoped decision to executed TRX and blocking coverage logs."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

from lot4_scoped_certificate import assess, require


def source_hash(repository):
    digest = hashlib.sha256()
    for folder in ("src", "tests", "scripts"):
        for path in sorted((repository / folder).rglob("*")):
            if (not path.is_file() or {"bin", "obj", "__pycache__"}.intersection(path.parts)
                    or path.suffix not in {".cs", ".csproj", ".py", ".json", ".props", ".targets"}):
                continue
            digest.update(path.relative_to(repository).as_posix().encode())
            digest.update(b"\0")
            digest.update(path.read_bytes())
    digest.update((repository / "docs/certification/LOT4_REFERENCE_CERTIFICATION.json").read_bytes())
    return digest.hexdigest()


def read_tests(paths):
    passed, failed, skipped = set(), 0, 0
    require(bool(paths), "Executed TRX files are required")
    for path in paths:
        root = ET.parse(path).getroot()
        methods = {}
        for test in root.iter():
            if test.tag.rsplit("}", 1)[-1] != "UnitTest":
                continue
            method = next((node for node in test.iter()
                           if node.tag.rsplit("}", 1)[-1] == "TestMethod"), None)
            if method is not None:
                methods[test.attrib["id"]] = (method.attrib["className"].split(",")[0]
                                              + "." + method.attrib["name"])
        outcomes = [node for node in root.iter() if node.tag.rsplit("}", 1)[-1] == "UnitTestResult"]
        counters = next((node for node in root.iter() if node.tag.rsplit("}", 1)[-1] == "Counters"), None)
        require(counters is not None and int(counters.attrib["total"]) == len(outcomes)
                and len(outcomes) > 0, "Missing or incomplete TRX result inventory: " + str(path))
        for result in outcomes:
            if result.attrib["outcome"] == "Passed":
                require(result.attrib["testId"] in methods, "TRX lacks executed method identity")
                passed.add(methods[result.attrib["testId"]])
            elif result.attrib["outcome"] == "Failed":
                failed += 1
            else:
                skipped += 1
    return sorted(passed), failed, skipped


def coverage_percent(log, prefix):
    match = re.search(re.escape(prefix) + r": (\d+)/(\d+)", log)
    require(match is not None and int(match[2]) > 0, "Missing blocking coverage measurement: " + prefix)
    return 100 * int(match[1]) / int(match[2])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repository", type=Path, default=Path.cwd())
    parser.add_argument("--capture-source", type=Path)
    parser.add_argument("--tested-source", type=Path)
    parser.add_argument("--coverage-log", type=Path)
    parser.add_argument("--lot2-certificate", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    repository = args.repository.resolve()
    current = source_hash(repository)
    if args.capture_source:
        args.capture_source.parent.mkdir(parents=True, exist_ok=True)
        args.capture_source.write_text(current + "\n")
        return
    require(all((args.tested_source, args.coverage_log, args.lot2_certificate, args.output)),
            "Tested-source fingerprint, actual coverage log, inherited certificate and output are mandatory")
    contract = json.loads((repository / "docs/certification/LOT4_REFERENCE_CERTIFICATION.json").read_text())
    passed, failed, skipped = read_tests(list((repository / "TestResults").rglob("*.trx")))
    log = args.coverage_log.read_text()
    require("Verified " in log and "NUnit tests across" in log and "ERROR:" not in log,
            "Retain the successful blocking verify-test-results.py log")
    inherited_bytes = args.lot2_certificate.read_bytes()
    inherited = json.loads(inherited_bytes)
    receipt = {"SourceSha256": current, "TestedSourceSha256": args.tested_source.read_text().strip(),
               "PassedTests": passed, "Failed": failed, "Skipped": skipped,
               "GlobalCoveragePercent": coverage_percent(log, "Solution line coverage"),
               "ChangedCoveragePercent": coverage_percent(log, "Changed C# line coverage"),
               "InheritedCertificateSha256": hashlib.sha256(inherited_bytes).hexdigest(),
               "Lot2": inherited}
    verdict = assess(contract, receipt)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps({**verdict, "CertificateId": contract["CertificateId"],
                                      "ExecutedReceipt": receipt}, indent=2) + "\n")
    print(json.dumps(verdict))


if __name__ == "__main__":
    main()
