"""Offline SQLite backup, verified restore and incident preservation without extra dependencies.

Writers outside SQLite (notably document content writers) must also be stopped.
SQLite write reservations cover all databases before the first snapshot is copied.
"""
from contextlib import ExitStack, closing, contextmanager
from datetime import datetime, timezone
import hashlib
import json
import math
from pathlib import Path, PurePosixPath
import re
import shutil
import sqlite3
import tempfile
import time

REQUIRED_DOMAINS = {"Equity", "Macro", "News", "Risk"}


def _hash(path):
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def _name(name):
    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_-]{0,63}", name):
        raise ValueError("Invalid logical store name")
    return name


def _databases(databases, *, require_all=True):
    if not databases:
        raise ValueError("At least one database is required")
    if require_all and not REQUIRED_DOMAINS.issubset(databases):
        raise ValueError("All four specialist domains are required; add other research/trading stores explicitly")
    result = {_name(name): Path(path).resolve() for name, path in databases.items()}
    if len(set(result.values())) != len(result) or any(not path.is_file() for path in result.values()):
        raise ValueError("Database files must exist at distinct paths")
    return result


@contextmanager
def _staging(destination):
    destination = Path(destination).resolve()
    if destination.exists():
        raise FileExistsError(destination)
    destination.parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix="." + destination.name + ".staging-", dir=destination.parent))
    try:
        yield staging
        if destination.exists():
            raise FileExistsError(destination)
        staging.rename(destination)
    finally:
        if staging.exists():
            shutil.rmtree(staging)


def _connect(path, readonly=False):
    return sqlite3.connect(path.as_uri() + ("?mode=ro" if readonly else "?mode=rw"), uri=True, timeout=0)


def _quote(identifier):
    return '"' + identifier.replace('"', '""') + '"'


def _inspect(connection):
    integrity = connection.execute("PRAGMA integrity_check").fetchall()
    violations = connection.execute("PRAGMA foreign_key_check").fetchall()
    if integrity != [("ok",)] or violations:
        raise ValueError("Database integrity or foreign-key verification failed: " + repr((integrity, violations)))
    schema = connection.execute("SELECT type,name,tbl_name,sql FROM sqlite_master ORDER BY type,name").fetchall()
    schema_hash = hashlib.sha256(json.dumps(schema, ensure_ascii=False).encode()).hexdigest()
    tables = {}
    for (table,) in connection.execute("SELECT name FROM sqlite_master WHERE type='table' ORDER BY name").fetchall():
        columns = [row[1] for row in connection.execute("PRAGMA table_info(" + _quote(table) + ")")]
        order = ",".join("typeof(" + _quote(col) + "),quote(" + _quote(col) + ") COLLATE BINARY" for col in columns)
        digest, count = hashlib.sha256(), 0
        for row in connection.execute("SELECT * FROM " + _quote(table) + " ORDER BY " + order):
            values = [{"BlobHex": value.hex()} if isinstance(value, bytes) else value for value in row]
            digest.update((json.dumps(values, ensure_ascii=False, separators=(",", ":")) + "\n").encode())
            count += 1
        tables[table] = {"Rows": count, "ContentSha256": digest.hexdigest()}
    return {"Integrity": "Passed", "ForeignKeyViolations": 0, "SchemaSha256": schema_hash, "Tables": tables}


def _seal(directory, manifest):
    manifest["Files"] = {p.relative_to(directory).as_posix(): {"Sha256": _hash(p), "Bytes": p.stat().st_size}
                         for p in sorted(directory.rglob("*")) if p.is_file()}
    data = (json.dumps(manifest, indent=2, ensure_ascii=False) + "\n").encode()
    (directory / "manifest.json").write_bytes(data)
    (directory / "manifest.sha256").write_text(hashlib.sha256(data).hexdigest() + "\n")


def create_backup(databases, destination, *, writers_stopped=False, content_roots=None):
    if not writers_stopped:
        raise ValueError("Stop all application/content writers before taking the offline backup")
    databases = _databases(databases)
    destination = Path(destination).resolve()
    contents = {_name(name): Path(path).resolve() for name, path in (content_roots or {}).items()}
    if any(not path.is_dir() or destination.is_relative_to(path) for path in contents.values()):
        raise ValueError("Content roots must exist and cannot contain the backup destination")
    if any(p.is_symlink() for path in contents.values() for p in path.rglob("*")):
        raise ValueError("Content symlinks are not a self-contained recovery corpus")
    manifest = {"SchemaVersion": 1, "Kind": "OfflineBackup", "WritersStopped": True, "Databases": {},
                "ContentRoots": sorted(contents), "CrossDatabaseSnapshot": "All SQLite write reservations held before copying"}
    with _staging(destination) as staging, ExitStack() as connections:
        locks = {}
        for name, path in sorted(databases.items()):
            connection = connections.enter_context(closing(_connect(path)))
            connection.execute("BEGIN IMMEDIATE")
            locks[name] = connection
        manifest["CapturedAtUtc"] = datetime.now(timezone.utc).isoformat()
        for name, path in sorted(databases.items()):
            original = _inspect(locks[name])
            relative = "databases/" + name + ".db"
            target = staging / relative
            target.parent.mkdir(exist_ok=True)
            with closing(_connect(path, readonly=True)) as source, closing(sqlite3.connect(target)) as copied:
                source.backup(copied)
                if _inspect(copied) != original:
                    raise ValueError("Snapshot differs from the locked source: " + name)
            manifest["Databases"][name] = {"File": relative, **original}
        for name, path in sorted(contents.items()):
            shutil.copytree(path, staging / "content" / name)
        _seal(staging, manifest)
    return manifest


def _read_manifest(directory):
    directory = Path(directory).resolve()
    if any(p.is_symlink() for p in directory.rglob("*")):
        raise ValueError("Recovery package cannot contain symlinks")
    data = (directory / "manifest.json").read_bytes()
    if hashlib.sha256(data).hexdigest() != (directory / "manifest.sha256").read_text().strip():
        raise ValueError("Manifest checksum mismatch")
    manifest = json.loads(data)
    if manifest.get("SchemaVersion") != 1 or manifest.get("Kind") != "OfflineBackup" or not REQUIRED_DOMAINS.issubset(manifest.get("Databases", {})):
        raise ValueError("Incomplete or unsupported recovery manifest")
    expected_files = set(manifest["Files"])
    actual_files = {p.relative_to(directory).as_posix() for p in directory.rglob("*") if p.is_file()}
    if actual_files != expected_files | {"manifest.json", "manifest.sha256"}:
        raise ValueError("Unexpected or missing recovery package files")
    for relative, expected in manifest["Files"].items():
        path = PurePosixPath(relative)
        if path.is_absolute() or ".." in path.parts or "\\" in relative:
            raise ValueError("Unsafe manifest path")
        file = directory / relative
        if not file.is_file() or file.stat().st_size != expected["Bytes"] or _hash(file) != expected["Sha256"]:
            raise ValueError("Recovery file checksum mismatch: " + relative)
    for name, item in manifest["Databases"].items():
        if item["File"] != "databases/" + _name(name) + ".db" or item["File"] not in expected_files:
            raise ValueError("Invalid database path in recovery manifest")
    return manifest


def restore_backup(backup, destination, *, recovery_time, maximum_data_loss, maximum_restore_duration):
    started = time.monotonic()
    if recovery_time.tzinfo is None or any(not math.isfinite(value.total_seconds()) or value.total_seconds() < 0
                                         for value in (maximum_data_loss, maximum_restore_duration)):
        raise ValueError("Recovery time must be timezone-aware and recovery budgets nonnegative and finite")
    manifest = _read_manifest(backup)
    captured = datetime.fromisoformat(manifest["CapturedAtUtc"])
    data_loss = (recovery_time - captured).total_seconds()
    if data_loss < 0 or data_loss > maximum_data_loss.total_seconds():
        raise ValueError("Backup does not meet the declared RPO at the requested recovery time")
    with _staging(destination) as staging:
        shutil.copytree(backup, staging, dirs_exist_ok=True)
        _read_manifest(staging)
        for name, expected in manifest["Databases"].items():
            with closing(_connect(staging / expected["File"], readonly=True)) as connection:
                observed = _inspect(connection)
            if observed != {key: value for key, value in expected.items() if key != "File"}:
                raise ValueError("Restored logical contents or schema mismatch: " + name)
        elapsed = time.monotonic() - started
        if elapsed > maximum_restore_duration.total_seconds():
            raise ValueError("Restore exceeds the declared RTO")
        report = {"Accepted": True, "BackupCapturedAtUtc": manifest["CapturedAtUtc"],
                  "RecoveryTimeUtc": recovery_time.isoformat(), "DataLossSeconds": data_loss,
                  "RestoreDurationSeconds": elapsed, "MaximumDataLossSeconds": maximum_data_loss.total_seconds(),
                  "MaximumRestoreDurationSeconds": maximum_restore_duration.total_seconds(),
                  "BackupManifestSha256": _hash(Path(backup) / "manifest.json"),
                  "Scope": "Declared database and external content files only"}
        (staging / "recovery-report.json").write_text(json.dumps(report, indent=2) + "\n")
    return report


def capture_incident(databases, destination, *, incident_id, notes, writers_stopped=False):
    if not writers_stopped or not incident_id.strip() or not notes.strip():
        raise ValueError("Stop all writers and provide the incident ID and observed symptoms/disk-health notes")
    databases = _databases(databases, require_all=False)
    report = {"SchemaVersion": 1, "Kind": "IncidentEvidence", "IncidentId": incident_id, "Notes": notes,
              "CapturedAtUtc": datetime.now(timezone.utc).isoformat(), "RootCause": "Unresolved",
              "AutomaticRepairPerformed": False, "Databases": {}}
    with _staging(destination) as staging:
        for name, path in sorted(databases.items()):
            originals = staging / "originals" / name
            originals.mkdir(parents=True)
            inputs = [candidate for suffix in ("", "-wal", "-shm", "-journal") if (candidate := Path(str(path) + suffix)).is_file()]
            before = {candidate: _hash(candidate) for candidate in inputs}
            for candidate in inputs:
                shutil.copy2(candidate, originals / candidate.name)
                if _hash(originals / candidate.name) != before[candidate]:
                    raise ValueError("Incident copy differs from the preserved source")
            # Analyze expendable copies; SQLite recovery must never modify the forensic originals.
            with tempfile.TemporaryDirectory(prefix="algotrader-incident-analysis-") as temporary:
                analysis = Path(temporary)
                for candidate in originals.iterdir():
                    shutil.copy2(candidate, analysis / candidate.name)
                try:
                    with closing(_connect(analysis / path.name)) as connection:
                        report["Databases"][name] = _inspect(connection)
                except (sqlite3.DatabaseError, ValueError) as error:
                    report["Databases"][name] = {"Integrity": "Failed", "Error": str(error)}
            if any(_hash(candidate) != digest for candidate, digest in before.items()):
                raise ValueError("Incident source changed during capture; evidence was not published")
        _seal(staging, report)
    return report
