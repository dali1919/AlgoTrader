"""Historical passing executions cannot be silently relabeled as current-source verification."""
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from certification_catalog import validate_source_bindings, validate_test_bindings


class HistoricalSourceBindingTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.source = "src/Example/Selector.cs"
        self.archive = "docs/certification/evidence/lot2/baseline-src/" + self.source
        self.registry_path = "docs/certification/evidence/lot2/lot1-source-history.json"
        self.catalog = {"BaselineSourceCommit": "baseline", "SourceHashes": {self.source: self.digest(b"original")}}
        self.write(self.source, b"changed")
        self.write(self.archive, b"original")
        self.registry = {"BaselineCommit": "baseline", "AssessmentScope": "HistoricalLot1Only", "SourceArchives": {self.source: self.archive}}
        self.write(self.registry_path, json.dumps(self.registry).encode())
        self.report = {"FileHashes": {name: self.digest((self.root / name).read_bytes()) for name in (self.source, self.archive, self.registry_path)}}
        self.save_report()

    def write(self, path, data):
        target = self.root / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)

    def save_report(self):
        self.write("docs/certification/LOT2_INTEGRITY.json", json.dumps(self.report).encode())

    @staticmethod
    def digest(data):
        return hashlib.sha256(data).hexdigest()

    def test_archived_baseline_and_fresh_current_binding_are_both_required(self):
        self.assertEqual(validate_source_bindings(self.catalog, self.root), [])

    def test_old_execution_does_not_cover_unbound_current_changes(self):
        self.write(self.source, b"another edit")
        self.assertTrue(validate_source_bindings(self.catalog, self.root))

    def test_tampered_archive_cannot_rewrite_baseline(self):
        self.write(self.archive, b"changed")
        self.assertTrue(validate_source_bindings(self.catalog, self.root))

    def test_wrong_baseline_and_out_of_scope_archive_paths_are_rejected(self):
        for key, value in (("BaselineCommit", "another"), ("AssessmentScope", "CurrentCertification"),
                           ("SourceArchives", {self.source: "../outside.cs"})):
            registry = {**self.registry, key: value}
            self.write(self.registry_path, json.dumps(registry).encode())
            self.assertTrue(validate_source_bindings(self.catalog, self.root))

    def test_generated_report_binds_every_archived_source_to_the_current_file(self):
        from lot2_certification import build_report
        repository = Path(__file__).resolve().parents[2]
        registry = json.loads((repository / self.registry_path).read_text())
        report = build_report(repository)
        for original, archive in registry['SourceArchives'].items():
            self.assertTrue(original in report['FileHashes'], 'Missing current source binding: '+original)
            self.assertTrue(archive in report['FileHashes'], 'Missing historical archive binding: '+archive)

    def test_historical_test_hash_never_claims_fresh_execution_of_changed_tests(self):
        name = "tests/Example/StoreTests.cs"
        archived = "docs/certification/evidence/lot2/baseline-src/" + name
        self.write(name, b"changed test")
        self.write(archived, b"original test")
        catalog = {"BaselineSourceCommit": "baseline", "TestHashes": {name: self.digest(b"original test")}}
        registry = {**self.registry, "TestArchives": {name: archived}}
        self.write(self.registry_path, json.dumps(registry).encode())
        self.report["FileHashes"].update({path: self.digest((self.root / path).read_bytes())
                                          for path in (name, archived, self.registry_path)})
        self.save_report()
        self.assertEqual(validate_test_bindings(catalog, self.root), [])
        self.write(name, b"another changed test")
        self.assertTrue(validate_test_bindings(catalog, self.root))


if __name__ == "__main__":
    unittest.main()
