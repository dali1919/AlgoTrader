"""Synthetic and actual-corpus recovery configurations must not collide."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("recovery_drill", Path(__file__).resolve().parents[1] / "test-recovery-drill.py")
drill = importlib.util.module_from_spec(spec)
spec.loader.exec_module(drill)

SCOPE = "Synthetic production-schema recovery drill; not operational corpus qualification"

class RecoveryFixtureSelectionTests(unittest.TestCase):
    def test_newer_actual_corpus_cannot_shadow_synthetic_fixture(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            fixture = root / "TestResults/DataCertification/recovery-configuration.json"
            fixture.parent.mkdir(parents=True)
            fixture.write_text(json.dumps({"Scope": SCOPE}))
            actual = root / "TestResults/ReferenceDeployment/run/recovery-configuration.json"
            actual.parent.mkdir(parents=True)
            actual.write_text(json.dumps({"Scope": "Actual retained market corpus"}))
            self.assertEqual(drill.select_fixture_configuration(root)[0], fixture)

    def test_actual_corpus_alone_cannot_replace_required_fixture(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            actual = root / "ReferenceDeployment/recovery-configuration.json"
            actual.parent.mkdir()
            actual.write_text(json.dumps({"Scope": SCOPE}))
            with self.assertRaises(ValueError):
                drill.select_fixture_configuration(root)

    def test_wrong_scope_in_fixture_directory_is_rejected(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            fixture = root / "DataCertification/recovery-configuration.json"
            fixture.parent.mkdir()
            fixture.write_text(json.dumps({"Scope": "Actual market corpus"}))
            with self.assertRaises(ValueError):
                drill.select_fixture_configuration(root)
