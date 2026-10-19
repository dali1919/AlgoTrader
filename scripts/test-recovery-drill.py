#!/usr/bin/env python3
"""Run recovery acceptance against the synthetic corpus emitted by NUnit's production stores."""
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
import sys
import uuid
from sqlite_recovery import create_backup, restore_backup


def select_fixture_configuration(repository):
    # The actual-corpus campaign emits the same file name under a different scope.
    candidates = [path for path in repository.rglob("recovery-configuration.json")
                  if path.parent.name == "DataCertification"]
    if not candidates:
        raise ValueError("NUnit did not emit the required synthetic recovery corpus configuration")
    configuration_path = max(candidates, key=lambda path: path.stat().st_mtime_ns)
    configuration = json.loads(configuration_path.read_text())
    if configuration.get("Scope") != "Synthetic production-schema recovery drill; not operational corpus qualification":
        raise ValueError("The CI drill only accepts its explicitly synthetic NUnit corpus")
    return configuration_path, configuration


def main():
    repository = Path(__file__).resolve().parents[1]
    configuration_path, configuration = select_fixture_configuration(repository)
    directory = repository / "TestResults/RecoveryDrill" / str(uuid.uuid4())
    backup = directory / "backup"
    restored = directory / "restored"
    manifest = create_backup(configuration["Databases"], backup, writers_stopped=True, content_roots=configuration["ContentRoots"])
    result = restore_backup(backup, restored, recovery_time=datetime.now(timezone.utc),
                            maximum_data_loss=timedelta(minutes=15), maximum_restore_duration=timedelta(seconds=60))
    sources = ["scripts/sqlite_recovery.py", "scripts/test-recovery-drill.py",
               "tests/Certification/AlgoTrader.Tests.DataCertification/Tests/RecoveryCorpusCertificationTests.cs"]
    report = {"Scope": configuration["Scope"], "FixtureBudgetsOnly": True, "Recovery": result,
              "Databases": manifest["Databases"], "Files": manifest["Files"],
              "SourceHashes": {path: hashlib.sha256((repository / path).read_bytes()).hexdigest() for path in sources}}
    tables = [table for domain in manifest["Databases"].values() for table in domain["Tables"].values()]
    if not result["Accepted"] or any(domain["Integrity"] != "Passed" or domain["ForeignKeyViolations"] for domain in manifest["Databases"].values()):
        raise ValueError("Recovery drill did not satisfy the declared fixture acceptance")
    output = repository / "TestResults/RecoveryDrill/drill.json"
    output.write_text(json.dumps(report, indent=2) + "\n")
    print(f"PASS: recovered {len(manifest['Databases'])} production-schema domains; {len(tables)} tables; "
          f"{sum(table['Rows'] for table in tables)} rows; external content; all hashes/integrity/FKs verified")
    print(f"Fixture restore duration {result['RestoreDurationSeconds']:.3f}s; production SLO qualification remains open")
    return 0


if __name__ == "__main__":
    sys.exit(main())
