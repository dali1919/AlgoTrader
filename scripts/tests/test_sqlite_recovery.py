"""Exercise backup/recovery acceptance against real temporary SQLite databases and files."""
from contextlib import closing
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
import sqlite3
import sys
import tempfile
import unittest
from unittest.mock import patch
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from sqlite_recovery import create_backup, restore_backup, capture_incident


class SqliteRecoveryTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.databases = {name: self.root / (name.lower() + ".db") for name in ("Equity", "Macro", "News", "Risk")}
        for name, path in self.databases.items():
            with closing(sqlite3.connect(path)) as db, db:
                db.executescript("PRAGMA journal_mode=WAL; CREATE TABLE inputs(id INTEGER PRIMARY KEY, payload BLOB NOT NULL);"
                                 "CREATE TABLE links(id INTEGER REFERENCES inputs(id)); CREATE INDEX payload_index ON inputs(payload);")
                db.execute("INSERT INTO inputs VALUES(1,?)", (b"immutable:\x00\xff" + name.encode(),))
                db.execute("INSERT INTO links VALUES(1)")
            db.close()
        self.backup = self.root / "backup"

    def backup_now(self, **kwargs):
        return create_backup(self.databases, self.backup, writers_stopped=True, **kwargs)

    def restore_now(self, backup=None, **kwargs):
        return restore_backup(backup or self.backup, self.root / "restored",
                              recovery_time=kwargs.pop("recovery_time", datetime.now(timezone.utc)),
                              maximum_data_loss=kwargs.pop("maximum_data_loss", timedelta(minutes=1)),
                              maximum_restore_duration=kwargs.pop("maximum_restore_duration", timedelta(minutes=1)), **kwargs)

    def test_full_roundtrip_preserves_all_domains_blob_content_and_committed_wal(self):
        content = self.root / "document-content"
        content.mkdir()
        (content / "retained.txt").write_text("A retained document: é €")
        with closing(sqlite3.connect(self.databases["Risk"])) as writer, writer:
            writer.execute("INSERT INTO inputs VALUES(2,?)", (b"WAL committed",))
            writer.commit()
            manifest = self.backup_now(content_roots={"documents": content})
        report = self.restore_now()
        self.assertEqual(set(manifest["Databases"]), set(self.databases))
        self.assertTrue(report["Accepted"])
        self.assertEqual((self.root / "restored/content/documents/retained.txt").read_text(), "A retained document: é €")
        for name in self.databases:
            relative = manifest["Databases"][name]["File"]
            with closing(sqlite3.connect(self.root / "restored" / relative)) as restored, closing(sqlite3.connect(self.databases[name])) as source, restored, source:
                self.assertEqual(restored.execute("SELECT * FROM inputs ORDER BY id").fetchall(), source.execute("SELECT * FROM inputs ORDER BY id").fetchall())
                self.assertEqual(restored.execute("PRAGMA integrity_check").fetchall(), [("ok",)])
                self.assertEqual(restored.execute("PRAGMA foreign_key_check").fetchall(), [])

    def test_writers_stopped_acknowledgement_is_required(self):
        with self.assertRaises(ValueError):
            create_backup(self.databases, self.backup)
        self.assertFalse(self.backup.exists())

    def test_pending_writer_prevents_publication_and_does_not_lose_its_transaction(self):
        with closing(sqlite3.connect(self.databases["News"])) as writer, writer:
            writer.execute("INSERT INTO inputs VALUES(2,?)", (b"pending",))
            with self.assertRaises(sqlite3.OperationalError):
                self.backup_now()
            self.assertFalse(self.backup.exists())
            self.assertEqual(writer.execute("SELECT COUNT(*) FROM inputs").fetchone()[0], 2)
        self.assertEqual(list(self.root.glob(".*.staging-*")), [])

    def test_missing_database_cannot_be_silently_created_or_omitted(self):
        self.databases["Macro"].unlink()
        with self.assertRaises(ValueError):
            self.backup_now()
        self.assertFalse(self.databases["Macro"].exists())
        self.assertFalse(self.backup.exists())

    def test_missing_domain_and_aliased_paths_are_rejected(self):
        for databases in ({k: v for k, v in self.databases.items() if k != "Risk"},
                          {**self.databases, "Risk": self.databases["Macro"]}):
            with self.assertRaises(ValueError):
                create_backup(databases, self.backup, writers_stopped=True)

    def test_foreign_key_violation_blocks_backup(self):
        with closing(sqlite3.connect(self.databases["Equity"])) as db, db:
            db.execute("INSERT INTO links VALUES(999)")
        with self.assertRaises(ValueError):
            self.backup_now()
        self.assertFalse(self.backup.exists())

    def test_existing_destination_is_never_overwritten(self):
        self.backup_now()
        before = (self.backup / "manifest.json").read_bytes()
        with self.assertRaises(FileExistsError):
            self.backup_now()
        self.assertEqual((self.backup / "manifest.json").read_bytes(), before)
        (self.root / "restored").mkdir()
        with self.assertRaises(FileExistsError):
            self.restore_now()

    def test_tampered_database_is_rejected_before_restore_publication(self):
        manifest = self.backup_now()
        path = self.backup / manifest["Databases"]["Risk"]["File"]
        with path.open("ab") as output:
            output.write(b"tampered")
        with self.assertRaises(ValueError):
            self.restore_now()
        self.assertFalse((self.root / "restored").exists())

    def test_manifest_tampering_is_rejected(self):
        self.backup_now()
        with (self.backup / "manifest.json").open("ab") as output:
            output.write(b" ")
        with self.assertRaises(ValueError):
            self.restore_now()

    def test_stale_backup_exceeds_rpo(self):
        self.backup_now()
        with self.assertRaises(ValueError):
            self.restore_now(recovery_time=datetime.now(timezone.utc) + timedelta(hours=1))
        self.assertFalse((self.root / "restored").exists())

    def test_restore_deadline_exceeds_rto_and_leaves_no_published_restore(self):
        self.backup_now()
        with patch("sqlite_recovery.time.monotonic", side_effect=[0.0, 61.0]):
            with self.assertRaises(ValueError):
                self.restore_now(maximum_restore_duration=timedelta(seconds=60))
        self.assertFalse((self.root / "restored").exists())

    def test_future_backup_and_invalid_recovery_budgets_are_rejected(self):
        manifest = self.backup_now()
        captured = datetime.fromisoformat(manifest["CapturedAtUtc"])
        for args in ({"recovery_time": captured - timedelta(seconds=1)},
                     {"maximum_data_loss": timedelta(seconds=-1)},
                     {"maximum_restore_duration": timedelta(seconds=-1)}):
            with self.assertRaises(ValueError):
                self.restore_now(**args)

    def test_content_symlink_and_backup_inside_content_root_are_rejected(self):
        content = self.root / "content"
        content.mkdir()
        (content / "link").symlink_to(self.databases["Risk"])
        with self.assertRaises(ValueError):
            self.backup_now(content_roots={"documents": content})
        (content / "link").unlink()
        with self.assertRaises(ValueError):
            create_backup(self.databases, content / "backup", writers_stopped=True, content_roots={"documents": content})

    def test_manifest_path_traversal_is_rejected_even_with_updated_manifest_checksum(self):
        self.backup_now()
        manifest = json.loads((self.backup / "manifest.json").read_text())
        manifest["Files"]["../outside.db"] = manifest["Files"][next(iter(manifest["Files"]))]
        data = json.dumps(manifest).encode()
        (self.backup / "manifest.json").write_bytes(data)
        (self.backup / "manifest.sha256").write_text(hashlib.sha256(data).hexdigest())
        with self.assertRaises(ValueError):
            self.restore_now()

    def test_incident_preserves_corrupt_database_and_sidecars_without_claiming_a_root_cause(self):
        path = self.databases["Risk"]
        path.write_bytes(b"not a SQLite database" * 100)
        journal = Path(str(path) + "-journal")
        journal.write_bytes(b"retained journal")
        before = {p: p.read_bytes() for p in (path, journal)}
        incident = self.root / "incident"

        report = capture_incident(self.databases, incident, incident_id="INC-fixture", notes="Injected corrupt header; disk health unknown", writers_stopped=True)

        self.assertEqual(report["RootCause"], "Unresolved")
        self.assertFalse(report["AutomaticRepairPerformed"])
        self.assertEqual(report["Databases"]["Risk"]["Integrity"], "Failed")
        for original, data in before.items():
            self.assertEqual(original.read_bytes(), data)
            self.assertEqual((incident / "originals" / "Risk" / original.name).read_bytes(), data)
        self.assertTrue((incident / "manifest.sha256").is_file())


    def test_incident_subset_preserves_only_supplied_original_domains(self):
        subset = {name: self.databases[name] for name in ("Macro", "News", "Risk")}
        expected = {name: hashlib.sha256(Path(path).read_bytes()).hexdigest() for name, path in subset.items()}

        report = capture_incident(subset, self.root / "incident-subset", incident_id="retained-subset",
                                  notes="Only these originals were supplied; do not fabricate an Equity incident", writers_stopped=True)

        self.assertEqual(set(report["Databases"]), set(subset))
        self.assertFalse((self.root / "incident-subset/originals/Equity").exists())
        self.assertEqual({name: hashlib.sha256(Path(path).read_bytes()).hexdigest() for name, path in subset.items()}, expected)


if __name__ == "__main__":
    unittest.main()
