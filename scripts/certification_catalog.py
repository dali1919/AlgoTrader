"""Validate the versioned data-certification assessment against retained evidence."""

import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET


def validate_catalog(catalog, repository):
    repository = Path(repository).resolve()
    errors = []
    rows = catalog.get("Requirements", [])
    expected_ids = [f"DBR-{number:03}" for number in range(1, 125)]
    if [row.get("Id") for row in rows] != expected_ids:
        errors.append("Catalog must contain DBR-001 through DBR-124 exactly once in order")
    if catalog.get("CertificationVerdict") != "NotReady":
        errors.append("Lot 1 offline evidence cannot grant full Data Backtest-Ready certification")
    if len({row.get("Requirement") for row in rows}) != 124:
        errors.append("Acceptance requirement titles must be distinct")

    def file_at(path):
        candidate = (repository / path).resolve()
        if not candidate.is_relative_to(repository) or not candidate.is_file():
            raise ValueError("Missing or out-of-repository file: " + path)
        return candidate

    errors.extend(validate_source_bindings(catalog, repository))
    errors.extend(validate_test_bindings(catalog, repository))

    proof_cache = {}
    campaigns = ''.join(letter * count for letter, count in zip("ABCDEFGHIJKLMN",
                      [8, 10, 8, 8, 10, 12, 8, 10, 8, 8, 10, 8, 6, 10]))
    allowed_states = {"VerifiedOffline", "Partial", "NotRun", "Gap"}
    for position, row in enumerate(rows):
        prefix = str(row.get("Id")) + ": "
        if position >= len(campaigns) or row.get("Campaign") != campaigns[position]:
            errors.append(prefix + "invalid original campaign assignment")
        if row.get("Priority") not in {"P0", "P1"}:
            errors.append(prefix + "invalid priority")
        if row.get("Assessment") not in allowed_states:
            errors.append(prefix + "invalid assessment")
        for field in ("Requirement", "Given", "When", "Then", "Rationale", "NextAction"):
            if len(row.get(field, "").strip()) < 15:
                errors.append(prefix + "missing specific " + field)
        if not row.get("SourcePaths"):
            errors.append(prefix + "missing source entry points")
        for path in row.get("SourcePaths", []):
            if path not in catalog.get("SourceHashes", {}):
                errors.append(prefix + "source file has no baseline hash: " + path)

        verified = row.get("Assessment") == "VerifiedOffline"
        if verified:
            if row.get("Scope") != "SyntheticOfflineContract" or not row.get("Tests"):
                errors.append(prefix + "verified state requires explicit offline scope and tests")
            if row.get("GapIds"):
                errors.append(prefix + "verified requirement has unresolved gaps")
        elif not row.get("GapIds") or not row.get("FollowUpLot"):
            errors.append(prefix + "unresolved requirement needs a gap ID and follow-up lot")

        for test in row.get("Tests", []):
            path = test.get("File", "")
            if path not in catalog.get("TestHashes", {}):
                errors.append(prefix + "test file has no baseline hash")
            try:
                text = file_at(path).read_text()
                declaration = re.search(r"public\s+(?:static\s+)?(?:async\s+)?"
                                        r"[\w<>\[\],?]+\s+" + re.escape(test.get("Method", "")) + r"\s*\(", text)
                attributes = "" if declaration is None else text[text.rfind("}", 0, declaration.start()) + 1:declaration.start()]
                if declaration is None or not re.search(r"\[Test(?:\]|\(|Case|CaseSource)", attributes):
                    errors.append(prefix + "mapped method is not a declared NUnit test: " + test.get("Method", ""))
            except (OSError, ValueError) as error:
                errors.append(prefix + str(error))
            if verified and not test.get("Evidence"):
                errors.append(prefix + "verified test has no retained per-case execution")
            for proof in test.get("Evidence", []):
                try:
                    name = proof["File"]
                    if name not in proof_cache:
                        content = file_at(name).read_bytes()
                        proof_cache[name] = (hashlib.sha256(content).hexdigest(), ET.fromstring(content))
                    actual_hash, xml = proof_cache[name]
                    if actual_hash != proof["Sha256"]:
                        errors.append(prefix + "execution evidence fingerprint changed")
                    matching = [node for node in xml.iter("test-case")
                                if node.get("classname") == test["Class"] and node.get("methodname") == test["Method"]]
                    if not matching or len(matching) != proof["CaseCount"]:
                        errors.append(prefix + "missing or wrong execution case count")
                    if proof.get("Result") != "Passed" or any(node.get("result") != "Passed" for node in matching):
                        errors.append(prefix + "execution evidence includes a non-passing case")
                except (OSError, ValueError, KeyError, ET.ParseError) as error:
                    errors.append(prefix + "invalid execution evidence: " + str(error))
    return errors



def validate_source_bindings(catalog, repository):
    return _validate_historical_bindings(catalog, repository, "SourceHashes", "SourceArchives")


def validate_test_bindings(catalog, repository):
    return _validate_historical_bindings(catalog, repository, "TestHashes", "TestArchives")


def _validate_historical_bindings(catalog, repository, hashes_key, archives_key):
    repository = Path(repository).resolve()
    errors = []
    history_path = "docs/certification/evidence/lot2/lot1-source-history.json"
    try:
        history = json.loads((repository / history_path).read_text()) if (repository / history_path).is_file() else {}
        archives = history.get(archives_key, {})
        if archives and (history.get("BaselineCommit") != catalog.get("BaselineSourceCommit")
                         or history.get("AssessmentScope") != "HistoricalLot1Only"
                         or set(archives) - set(catalog.get(hashes_key, {}))):
            return ["Invalid historical source baseline/scope"]
        current = json.loads((repository / "docs/certification/LOT2_INTEGRITY.json").read_text()) if archives else {}
        for name, expected in catalog.get(hashes_key, {}).items():
            path = archives.get(name, name)
            if name in archives and path != "docs/certification/evidence/lot2/baseline-src/" + name:
                errors.append("Invalid historical source archive path: " + name)
                continue
            resolved = (repository / path).resolve()
            if not resolved.is_relative_to(repository) or hashlib.sha256(resolved.read_bytes()).hexdigest() != expected:
                errors.append("Stale " + hashes_key + " fingerprint: " + name)
            if name in archives:
                for binding in (name, path, history_path):
                    candidate = (repository / binding).resolve()
                    if not candidate.is_relative_to(repository) or hashlib.sha256(candidate.read_bytes()).hexdigest() != current.get("FileHashes", {}).get(binding):
                        errors.append("Historical proof requires a fresh Lot 2 source binding: " + binding)
    except (ValueError, OSError, KeyError) as error:
        errors.append("Invalid source binding: " + str(error))
    return errors
