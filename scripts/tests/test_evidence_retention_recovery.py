import importlib.util
from contextlib import closing
import json
from pathlib import Path
import sqlite3
import tempfile
import unittest
from unittest.mock import patch

SCRIPT = Path(__file__).resolve().parents[1] / 'evidence-retention-recovery.py'
spec = importlib.util.spec_from_file_location('evidence_recovery', SCRIPT)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class EvidenceRetentionRecoveryTests(unittest.TestCase):
    def test_snapshot_and_restore_close_every_database_connection(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            corpus = root / 'corpus'
            corpus.mkdir()
            with closing(sqlite3.connect(corpus / 'risk.db')) as connection, connection:
                connection.execute('CREATE TABLE prices(value INTEGER)')
                connection.execute('INSERT INTO prices VALUES(100)')
            opened = []
            original_connect = sqlite3.connect

            def tracked_connect(*args, **kwargs):
                connection = original_connect(*args, **kwargs)
                opened.append(connection)
                return connection

            with patch.object(module.sqlite3, 'connect', side_effect=tracked_connect):
                module.snapshot(corpus, root / 'snapshot', ['risk.db'], [], {})
                module.restore(root / 'snapshot', root / 'restored', root / 'audit.jsonl')
            try:
                self.assertGreater(len(opened), 0)
                for connection in opened:
                    with self.assertRaises(sqlite3.ProgrammingError):
                        connection.execute('SELECT 1')
            finally:
                for connection in opened:
                    connection.close()

    def test_snapshot_restore_and_retention_preserve_referenced_evidence(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            corpus = root / 'corpus'
            corpus.mkdir()
            evidence = corpus / 'referenced.json'
            evidence.write_text('{"release":"2008-09-15","value":100}')
            orphan = corpus / 'orphan.txt'
            orphan.write_text('unreferenced diagnostic')
            database = corpus / 'risk.db'
            with closing(sqlite3.connect(database)) as connection, connection:
                connection.execute('CREATE TABLE prices(value INTEGER)')
                connection.execute('INSERT INTO prices VALUES(100)')
            protection = module.protect(corpus, ['referenced.json', 'risk.db'])
            snapshot = root / 'snapshot'
            module.snapshot(corpus, snapshot, ['risk.db'], ['referenced.json'], protection)
            audit = root / 'audit.jsonl'
            module.retain(corpus, ['orphan.txt'], protection, audit)
            self.assertFalse(orphan.exists())
            self.assertTrue(evidence.exists())
            with self.assertRaises(ValueError):
                module.retain(corpus, ['referenced.json'], protection, audit)
            with self.assertRaises(ValueError):
                module.retain(corpus, ['../outside'], protection, audit)
            with self.assertRaises(ValueError):
                module.retain(corpus, ['risk.db'], protection, audit)
            restored = root / 'restored'
            module.restore(snapshot, restored, audit)
            self.assertEqual(evidence.read_bytes(), (restored / 'referenced.json').read_bytes())
            with closing(sqlite3.connect(restored / 'risk.db')) as connection:
                self.assertEqual([(100,)], connection.execute('SELECT value FROM prices').fetchall())
            records = [json.loads(line) for line in audit.read_text().splitlines()]
            self.assertEqual(['retention', 'retention', 'restore'], [row['operation'] for row in records])
            self.assertEqual(['orphan.txt'], records[1]['deleted'])

    def test_restore_rejects_tampering_and_existing_destination(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            corpus = root / 'corpus'
            corpus.mkdir()
            (corpus / 'reference.txt').write_text('original')
            snapshot = root / 'snapshot'
            protection = module.protect(corpus, ['reference.txt'])
            module.snapshot(corpus, snapshot, [], ['reference.txt'], protection)
            existing = root / 'existing'
            existing.mkdir()
            with self.assertRaises(FileExistsError):
                module.restore(snapshot, existing, root / 'audit.jsonl')
            (snapshot / 'reference.txt').write_text('tampered')
            with self.assertRaises(ValueError):
                module.restore(snapshot, root / 'restored', root / 'audit.jsonl')
            self.assertFalse((root / 'restored').exists())

    def test_restore_rejects_undeclared_file_and_symbolic_link(self):
        for injection in ('file', 'symlink'):
            with self.subTest(injection=injection), tempfile.TemporaryDirectory() as temporary:
                root = Path(temporary)
                corpus = root / 'corpus'
                corpus.mkdir()
                (corpus / 'reference.txt').write_text('original')
                snapshot = root / 'snapshot'
                module.snapshot(corpus, snapshot, [], ['reference.txt'], module.protect(corpus, ['reference.txt']))
                if injection == 'file':
                    (snapshot / 'unverified.txt').write_text('injected')
                else:
                    (snapshot / 'unverified.txt').symlink_to(corpus / 'reference.txt')
                with self.assertRaises(ValueError):
                    module.restore(snapshot, root / 'restored', root / 'audit.jsonl')
                self.assertFalse((root / 'restored').exists())

    def test_snapshot_rejects_stale_protection_before_creating_backup(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            corpus = root / 'corpus'
            corpus.mkdir()
            reference = corpus / 'reference.txt'
            reference.write_text('original')
            protection = module.protect(corpus, ['reference.txt'])
            reference.write_text('changed')
            with self.assertRaises(ValueError):
                module.snapshot(corpus, root / 'snapshot', [], ['reference.txt'], protection)
            self.assertFalse((root / 'snapshot').exists())

    def test_retention_canonicalizes_operator_reference_names(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            reference = root / 'reference.txt'
            reference.write_text('immutable')
            protection = {'./reference.txt': module.protect(root, ['reference.txt'])['reference.txt']}
            with self.assertRaises(ValueError):
                module.retain(root, ['reference.txt'], protection, root / 'audit.jsonl')
            self.assertTrue(reference.exists())

