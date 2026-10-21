"""Retain the served strategy and both native ablations without a success claim."""
import copy
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("selection_execution", ROOT / "scripts/technical-learning.py")
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class SelectionDiagnosticsTests(unittest.TestCase):
    def rows(self):
        return [{"Symbol": "A", "AsOf": "2024-01-02T00:00:00Z", "LabelEndAt": "2024-02-01T00:00:00Z",
                 "ModelKnowledgeThrough": "2023-12-31T00:00:00Z", "TargetId": "target", "Horizon": "Medium",
                 "HorizonSessions": 63, "Algorithm": "LightGbm", "Cohort": "Development", "ModelId": "model",
                 "Fold": "fold", "Class": 1, "Probabilities": [.5, .5], "ReferenceProbabilities": [.5, .5],
                 "RawProbabilities": [.1, .9], "CalibratedProbabilities": [.3, .7], "PredictionMode": "Reference"}]

    def test_diagnostics_report_actual_variants_and_reference_mode_separately(self):
        policy = json.loads((ROOT / "research/technical-learning/acceptance-policy.json").read_text())
        with tempfile.TemporaryDirectory() as directory:
            source, output = Path(directory) / "rows.jsonl", Path(directory) / "result.json"
            source.write_text(json.dumps(self.rows()[0]) + "\n")

            MODULE.evaluate_file(source, policy, output)

            result = json.loads(output.read_text())
            self.assertEqual(result["Results"][0]["PredictionModeCounts"], {"Reference": 1})
            variants = result["VariantDiagnostics"][0]
            self.assertAlmostEqual(variants["Raw"]["BrierSkill"], .96)
            self.assertAlmostEqual(variants["Calibrated"]["BrierSkill"], .64)
            self.assertFalse(result["ScientificGatePassed"])

    def test_partial_or_invalid_variant_exports_fail_closed(self):
        for mutate in (lambda row: row.update(RawProbabilities=[.8, .8]),
                       lambda row: row.pop("CalibratedProbabilities"),
                       lambda row: row.update(PredictionMode="Invented"),
                       lambda row: row.update(Probabilities=[.2, .8])):
            rows = copy.deepcopy(self.rows())
            mutate(rows[0])
            with self.assertRaises(ValueError):
                MODULE.validate_observations(rows)

    def test_trial_identity_binds_calibration_and_serving_selection(self):
        request = json.loads((ROOT / "research/technical-learning/campaign.medium.three-class.exploratory.template.json").read_text())
        policy = json.loads((ROOT / "research/technical-learning/selection-policy.inherited.json").read_text())
        original = MODULE.enumerate_trials(request, policy)
        changed = copy.deepcopy(request)
        changed["Horizons"][0]["Selection"] = {"Enabled": True, "MinimumValidationDates": 63}

        modified = MODULE.enumerate_trials(changed, policy)

        self.assertTrue(set(row["Id"] for row in original).isdisjoint(row["Id"] for row in modified))


if __name__ == "__main__":
    unittest.main()
