import copy
import importlib.util
import math
from pathlib import Path
import unittest

SPEC = importlib.util.spec_from_file_location("directional", Path(__file__).parents[1] / "verify-directional-research.py")
ORACLE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(ORACLE)


class DirectionalOracleTests(unittest.TestCase):
    def setUp(self):
        self.protocol = dict(LookbackSessions=20, TrendSessions=10, HorizonSessions=5,
                             MinimumMove=0.005, VolatilityMultiplier=0.5, TrendMultiplier=0.5)
        self.levels = [100.0] * 50
        self.dates = list(range(50))

    def test_floor_is_relative_to_current_level(self):
        row = ORACLE.expected_row(self.levels, self.dates, 30, self.protocol)
        self.assertAlmostEqual(row["UpperLevel"], 100.5)
        self.assertAlmostEqual(row["LowerLevel"], 100 / 1.005)
        self.assertEqual(row["Outcome"], 1)

    def test_three_direction_labels_and_tail(self):
        for level, outcome in ((98, 0), (100, 1), (102, 2)):
            with self.subTest(level=level):
                changed = self.levels[:]
                changed[35] = level
                row = ORACLE.expected_row(changed, self.dates, 30, self.protocol)
                self.assertEqual(row["Outcome"], outcome)
        self.assertIsNone(ORACLE.expected_row(self.levels, self.dates, 49, self.protocol)["Outcome"])

    def test_future_data_do_not_change_thresholds(self):
        original = ORACLE.expected_row(self.levels, self.dates, 30, self.protocol)
        self.levels[35] = 70
        changed = ORACLE.expected_row(self.levels, self.dates, 30, self.protocol)
        self.assertEqual(original["Features"], changed["Features"])
        self.assertEqual(original["LogHalfWidth"], changed["LogHalfWidth"])
        self.assertNotEqual(original["Outcome"], changed["Outcome"])

    def test_trend_increases_width_but_does_not_shift_centre(self):
        self.levels = [100 * math.exp(i * 0.01) for i in range(50)]
        row = ORACLE.expected_row(self.levels, self.dates, 30, self.protocol)
        self.assertGreater(row["LogHalfWidth"], math.log(1.005))
        self.assertAlmostEqual(row["UpperLevel"] * row["LowerLevel"], row["ReferenceLevel"] ** 2)
        self.assertEqual(row["Outcome"], 2)

    def test_softmax_is_stable_for_extreme_logits(self):
        model = dict(Classifier=dict(Means=[0] * 7, Scales=[1] * 7,
                                    Weights=[[10000] + [0] * 7, [10001] + [0] * 7, [-10000] + [0] * 7]))
        result = ORACLE.probability(model, [0] * 7)
        self.assertAlmostEqual(sum(result), 1)
        self.assertGreater(result[1], result[0])

    def test_scores_reject_tampering(self):
        row = dict(Outcome=2, Probabilities=[0.2, 0.3, 0.5], GlobalBaseline=[0.2, 0.3, 0.5], AssetBaseline=[0.2, 0.3, 0.5])
        bins = [dict(Class=k, Bin=b, Count=int(b == int(row["Probabilities"][k] * 10)),
                     MeanProbability=row["Probabilities"][k] if b == int(row["Probabilities"][k] * 10) else None,
                     ObservedFrequency=int(k == 2) if b == int(row["Probabilities"][k] * 10) else None)
                for k in range(3) for b in range(10)]
        metrics = dict(Count=1, Brier=0.38, GlobalBaselineBrier=0.38, AssetBaselineBrier=0.38,
                       LogLoss=-math.log(0.5), Accuracy=1, ClassCounts=[0, 0, 1],
                       ConfusionMatrix=[[0, 0, 0], [0, 0, 0], [0, 0, 1]], Calibration=bins)
        ORACLE.verify_metrics([row], metrics)
        for field in ("Brier", "LogLoss", "Accuracy", "ClassCounts", "Calibration"):
            with self.subTest(field=field), self.assertRaises((ValueError, TypeError)):
                changed = copy.deepcopy(metrics)
                changed[field] = 99
                ORACLE.verify_metrics([row], changed)
        with self.assertRaises(ValueError):
            ORACLE.verify_metrics([dict(row, Probabilities=[0.2, 0.3, 0.7])], metrics)
