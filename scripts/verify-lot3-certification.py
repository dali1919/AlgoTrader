#!/usr/bin/env python3
"""Issue the declared Lot 3 safety qualification only from fresh passing TRX receipts."""

import argparse
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def capture_sources(root):
    contract = json.loads((root / "docs/certification/LOT3_SCOPE.json").read_text(encoding="utf-8"))
    paths = set(contract["BoundSourcePaths"])
    for folder in ("src", "tests", "scripts"):
        for path in (root / folder).rglob("*"):
            if path.is_file() and not any(
                    part in ("obj", "bin", "artifacts", "__pycache__") for part in path.relative_to(root).parts):
                paths.add(path.relative_to(root).as_posix())
    paths.update(path.relative_to(root).as_posix() for path in root.glob("*.sln"))
    for pattern in ("*.props", "*.targets", "global.json", "nuget.config", "NuGet.Config", ".github/workflows/*.yml"):
        paths.update(path.relative_to(root).as_posix() for path in root.glob(pattern) if path.is_file())
    paths.update(("docs/certification/LOT3_SCOPE.json", "docs/certification/LOT2_REFERENCE_CERTIFICATION.json"))
    return {path: digest(root / path) for path in sorted(paths)}


def qualify(root, receipts, source_receipt=None):
    contract_path = root / "docs/certification/LOT3_SCOPE.json"
    contract = json.loads(contract_path.read_text(encoding="utf-8"))
    lot2_path = root / "docs/certification/LOT2_REFERENCE_CERTIFICATION.json"
    lot2 = json.loads(lot2_path.read_text(encoding="utf-8"))
    if contract["InheritedCertificateId"] != lot2["CertificateId"] or contract["InheritedScope"] != lot2["Scope"]:
        raise ValueError("Lot 2 scope changed; Lot 3 must be reviewed before qualification")
    if contract["GlobalLot3Certified"] is not False or contract["FullGlobalReleaseEligible"] is not False:
        raise ValueError("Scoped safety evidence cannot grant global certification")
    requirements = contract["Requirements"]
    if {row["Id"] for row in requirements} != {f"DBR-{number:03d}" for number in range(27, 57)} or len(requirements) != 30:
        raise ValueError("The original 30 Lot 3 requirements must remain individually accounted for")
    for row in requirements:
        if row["ScopedDisposition"] not in ("MandatorySafetyControl", "OutsideDeclaredCorpus") or not row["Reason"]:
            raise ValueError("Every scoped disposition requires a concrete reason")
        if row["ScopedDisposition"] == "OutsideDeclaredCorpus" and row["Id"] not in ("DBR-033", "DBR-034", "DBR-044"):
            raise ValueError("Mandatory temporal guard cannot be excluded from the declared safety scope")
    if not receipts:
        raise ValueError("Fresh execution receipts are required")
    if source_receipt is None:
        raise ValueError("A source fingerprint captured before execution is required")
    if source_receipt != capture_sources(root):
        raise ValueError("Source changed after execution; rerun build and tests")
    results = set()
    passing_instances = 0
    receipt_hashes = {}
    for receipt in receipts:
        document = ET.parse(receipt)
        counters = document.find(".//{*}Counters")
        if counters is None or int(counters.get("total", "0")) == 0 or counters.get("total") != counters.get("passed"):
            raise ValueError(f"Receipt contains failed, missing or skipped tests: {receipt}")
        inventory = document.findall(".//{*}UnitTestResult")
        if len(inventory) != int(counters.get("total", "0")):
            raise ValueError(f"Result inventory disagrees with counters: {receipt}")
        definitions = {}
        for definition in document.findall(".//{*}TestDefinitions/{*}UnitTest"):
            method = definition.find("{*}TestMethod")
            identity = definition.get("id")
            if not identity or identity in definitions or method is None or not method.get("className") or not method.get("name"):
                raise ValueError("Missing or duplicate TRX test definition")
            class_name = method.get("className").split(",", 1)[0]
            method_name = method.get("name").split("(", 1)[0]
            definitions[identity] = class_name + "." + method_name
        seen = set()
        for result in inventory:
            if result.get("outcome") != "Passed":
                raise ValueError(f"Nonpassing test: {result.get('testName')}")
            identity = result.get("testId")
            if identity in seen:
                raise ValueError("Duplicate TRX result identity")
            if identity not in definitions:
                raise ValueError("Result has no matching TRX method definition")
            seen.add(identity)
            results.add(definitions[identity])
        passing_instances += len(inventory)
        receipt_hashes[str(receipt)] = digest(receipt)
    missing = [name for name in contract["RequiredMethods"] if name not in results]
    if missing:
        raise ValueError("Missing mandatory temporal execution: " + ", ".join(missing))
    source_hashes = {path: digest(root / path) for path in contract["BoundSourcePaths"]}
    return {
        "CertificateId": contract["CertificateId"],
        "Decision": "CertifiedForDeclaredTemporalSafetyScope",
        "InheritedCertificateId": lot2["CertificateId"],
        "Scope": lot2["Scope"],
        "GlobalLot3Certified": False,
        "FullGlobalReleaseEligible": False,
        "ContractSha256": digest(contract_path),
        "Lot2ContractSha256": digest(lot2_path),
        "SourceSha256": source_hashes,
        "ExecutionReceiptSha256": receipt_hashes,
        "PreExecutionSourceSha256": source_receipt,
        "PassingTestInstances": passing_instances,
        "MandatoryMethodsObserved": len(contract["RequiredMethods"]),
        "ExplicitExclusions": contract["ExplicitExclusions"],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--capture-source", type=Path)
    parser.add_argument("--source-receipt", type=Path)
    parser.add_argument("--trx", type=Path, action="append")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.capture_source:
        args.capture_source.parent.mkdir(parents=True, exist_ok=True)
        args.capture_source.write_text(json.dumps(capture_sources(args.root), indent=2) + "\n", encoding="utf-8")
        return
    if not args.source_receipt or not args.trx or not args.output:
        parser.error("Issuance requires --source-receipt, --trx and --output")
    source_receipt = json.loads(args.source_receipt.read_text(encoding="utf-8"))
    certificate = qualify(args.root, args.trx, source_receipt)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(certificate, indent=2) + "\n", encoding="utf-8")
    print(f"{certificate['Decision']}: {certificate['MandatoryMethodsObserved']} mandatory temporal methods observed")


if __name__ == "__main__":
    main()
