"""Regression tests for the retained price-reference maintenance gate."""
import importlib.util
import json
from pathlib import Path
import shutil
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("price_stability", ROOT / "scripts/verify-price-research-stability.py")
POLICY = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(POLICY)


class PriceResearchStabilityTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        policy_path = "docs/certification/PRICE_RESEARCH_STABILITY.json"
        self.copy(policy_path)
        self.policy = json.loads((ROOT / policy_path).read_text())
        for path in self.policy["PreservedFilesSha256"]:
            self.copy(path)
        self.copy(POLICY.MANIFEST)

    def copy(self, path):
        destination = self.root / path
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / path, destination)

    def test_current_reference_passes(self):
        result = POLICY.verify(self.root)
        self.assertEqual(result["Decision"], "FrozenPriceReferenceUnchanged")

    def test_resealed_manifest_and_corpus_are_rejected(self):
        path = next(path for path in self.policy["PreservedFilesSha256"] if path.endswith(".gz"))
        with (self.root / path).open("ab") as stream:
            stream.write(b"replacement")
        manifest = self.root / POLICY.MANIFEST
        data = json.loads(manifest.read_text())
        data["CompressedSha256"] = POLICY.digest(self.root / path)
        manifest.write_text(json.dumps(data))
        with self.assertRaises(ValueError):
            POLICY.verify(self.root)

    def test_manifest_drift_is_rejected(self):
        path = self.root / POLICY.MANIFEST
        data = json.loads(path.read_text())
        data["UncompressedSha256"] = "0" * 64
        path.write_text(json.dumps(data))
        with self.assertRaises(ValueError):
            POLICY.verify(self.root)

    def test_each_issued_certificate_is_preserved(self):
        for path in self.policy["PreservedFilesSha256"]:
            if "/corpus/" in path:
                continue
            with self.subTest(path=path):
                original = (self.root / path).read_bytes()
                (self.root / path).write_bytes(original + b"\n")
                with self.assertRaises(ValueError):
                    POLICY.verify(self.root)
                (self.root / path).write_bytes(original)

    def test_protocol_requires_original_parameters_and_folds(self):
        output = self.root / "campaign"
        output.mkdir()
        protocol = self.policy["ComparisonProtocol"]
        (output / "protocol.json").write_text(json.dumps(protocol))
        POLICY.verify(self.root, output)
        for key in ("protocol", "Folds", "EvaluationCutoff", "TemporalMode"):
            with self.subTest(key=key):
                changed = dict(protocol)
                changed[key] = None
                (output / "protocol.json").write_text(json.dumps(changed))
                with self.assertRaises(ValueError):
                    POLICY.verify(self.root, output)

    def test_missing_reference_fails_closed(self):
        (self.root / POLICY.MANIFEST).unlink()
        with self.assertRaises(FileNotFoundError):
            POLICY.verify(self.root)
