"""A review preview must expose evidence gaps without issuing a certificate."""
import copy
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot2_qualification import REQUIREMENTS, package_hash
from lot2_preflight import preflight


class Lot2PreflightTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.profile = {"SchemaVersion": 1, "Kind": "Operational", "Review": None,
            "Scope": {"From": "2020-01-01", "To": "2020-01-02", "Instruments": ["issuer"], "Calendars": ["NYSE"]},
            "Artifacts": {key: {"Path": "operational/" + key + ".json", "Sha256": None} for key in REQUIREMENTS},
            "Evidence": {key: key for key in REQUIREMENTS}}

    def test_unreviewed_package_reports_each_gap_without_changing_inputs_or_authorizing_release(self):
        original = copy.deepcopy(self.profile)
        result = preflight(self.profile, self.root)
        self.assertFalse(result["ReleaseEligible"])
        self.assertFalse(result["ReadyForReview"])
        self.assertEqual(result["Mode"], "DiagnosticOnly")
        self.assertEqual(result["Blockers"], REQUIREMENTS)
        self.assertEqual({row["Status"] for row in result["Requirements"]}, {"MissingEvidence"})
        self.assertEqual(len(result["ArtifactIssues"]), 10)
        self.assertEqual(result["PackageSha256"], package_hash(original))
        self.assertEqual(self.profile, original)
        self.assertEqual(list(self.root.iterdir()), [])

    def test_invalid_scope_is_not_hidden_by_missing_review(self):
        self.profile["Scope"]["To"] = "9999-01-01"
        with self.assertRaises(ValueError):
            preflight(self.profile, self.root)

    def test_unused_missing_artifact_prevents_readiness_and_symlink_escape_is_reported(self):
        self.profile["Artifacts"]["unused"] = {"Path": "../outside.json", "Sha256": "a" * 64}
        result = preflight(self.profile, self.root)
        issue = next(row for row in result["ArtifactIssues"] if row["Artifact"] == "unused")
        self.assertIn("escapes", issue["Reason"])
        self.assertFalse(result["ReadyForReview"])

    def test_preflight_cli_writes_diagnostic_but_exits_with_hold(self):
        path, output = self.root / "profile.json", self.root / "preflight.json"
        path.write_text(json.dumps(self.profile))
        script = Path(__file__).resolve().parents[1] / "qualify-lot2.py"
        process = subprocess.run([sys.executable, str(script), str(path), "--preflight", "--output", str(output)],
                                 capture_output=True, text=True)
        self.assertEqual(process.returncode, 2, process.stderr)
        self.assertFalse(json.loads(output.read_text())["ReleaseEligible"])
        self.assertEqual(json.loads(path.read_text()), self.profile)

    def test_invalid_kind_cannot_be_silently_converted_to_a_valid_preview(self):
        self.profile["Kind"] = "Invented"
        with self.assertRaises(ValueError):
            preflight(self.profile, self.root)
