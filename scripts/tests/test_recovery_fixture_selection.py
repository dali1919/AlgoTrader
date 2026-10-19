"""Actual-corpus receipts cannot shadow the retained synthetic recovery fixture."""
import json
from pathlib import Path
import sys
import tempfile
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import lot2_reference_deployment as deployment

class RecoveryFixtureSelectionTests(unittest.TestCase):
    def test_actual_configuration_uses_a_distinct_filename(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            path = deployment.write_reference_configuration(root, {"Scope": "Actual corpus"})
            self.assertEqual(path.name, "reference-deployment-configuration.json")
            self.assertEqual(list(root.rglob("recovery-configuration.json")), [])

    def test_newer_actual_configuration_cannot_shadow_synthetic_fixture(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            fixture = root / "DataCertification/recovery-configuration.json"
            fixture.parent.mkdir()
            fixture.write_text(json.dumps({"Scope": "Synthetic fixture"}))
            deployment.write_reference_configuration(root, {"Scope": "Actual corpus"})
            self.assertEqual(list(root.rglob("recovery-configuration.json")), [fixture])

    def test_reference_configuration_preserves_exact_database_inventory(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            value = {"Databases": {"Risk": "original/risk.db"}, "ContentRoots": {"inputs": "original/content"}}
            path = deployment.write_reference_configuration(root, value)
            self.assertEqual(json.loads(path.read_text()), value)
