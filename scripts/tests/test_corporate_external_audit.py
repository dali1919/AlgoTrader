import importlib.util
from pathlib import Path
import unittest
spec = importlib.util.spec_from_file_location('audit', Path(__file__).resolve().parents[1] / 'analyze-corporate-external.py')
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)

class CorporateAuditTests(unittest.TestCase):
    def test_label_uses_next_open_and_declared_cost(self):
        bars = [{'AvailableAt': 'a', 'Open': 10, 'Close': 200}, {'AvailableAt': 'b', 'Open': 100, 'Close': 100}, {'AvailableAt': 'c', 'Open': 200, 'Close': 106}]
        self.assertEqual(audit.price_label(bars, 'a', 2, 200, [-.05, .05]), 1)
        self.assertEqual(audit.price_label(bars, 'a', 2, 0, [-.05, .05]), 2)

    def test_label_must_mature_in_the_retained_price_series(self):
        with self.assertRaises(ValueError):
            audit.price_label([{'AvailableAt': 'a'}], 'a', 63, 20, [-.05, .05])

    def test_control_probability_tampering_is_rejected(self):
        row = {'Symbol': 'AAPL', 'DecisionAt': 'a', 'TargetId': 't', 'Class': 0, 'Mode': 'LearnedFusion', **{key: [.7,.3] for key in ('Technical','Fundamental','Grid','Learned')}}
        changed = dict(row, Learned=[.6,.4])
        with self.assertRaises(ValueError):
            audit.compare([row], [changed])

if __name__ == '__main__':
    unittest.main()
