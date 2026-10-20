import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('baseline_oracle', Path(__file__).parents[1] / 'verify-research-baseline.py')
oracle = importlib.util.module_from_spec(spec)
spec.loader.exec_module(oracle)


class BaselineOracleTests(unittest.TestCase):
    def setUp(self):
        self.rows = [dict(Probability=0.5, GlobalBaseline=0.2, AssetBaseline=0, Outcome=True),
                     dict(Probability=0.5, GlobalBaseline=0.2, AssetBaseline=0, Outcome=False)]
        self.metrics = dict(Count=2, Positives=1, Prevalence=0.5, Brier=0.25,
                            GlobalBaselineBrier=0.34, AssetBaselineBrier=0.5)

    def test_reference_scores_pass(self):
        oracle.verify_metrics(self.rows, self.metrics)

    def test_missing_predictions_reject(self):
        with self.assertRaises(ValueError):
            oracle.verify_metrics(self.rows[:1], self.metrics)

    def test_altered_scores_reject(self):
        for field in self.metrics:
            with self.subTest(field=field), self.assertRaises(ValueError):
                oracle.verify_metrics(self.rows, dict(self.metrics, **{field: 99}))

    def test_nonfinite_and_empty_reject(self):
        with self.assertRaises(ValueError):
            oracle.verify_metrics([dict(self.rows[0], Probability=float('nan')), self.rows[1]], self.metrics)
        with self.assertRaises(ValueError):
            oracle.verify_metrics([], self.metrics)
