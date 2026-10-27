import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('parity', Path(__file__).resolve().parents[1] / 'verify-new-panel-native.py')
parity = importlib.util.module_from_spec(spec)
spec.loader.exec_module(parity)


class NewPanelParityTests(unittest.TestCase):
    def test_identical_complete_features_pass(self):
        self.assertEqual(parity.compare([.1, .2, .25, -.05], [.1, .2, .25, -.05]), 'MatchedComplete')

    def test_native_only_coverage_blocks_parity(self):
        self.assertEqual(parity.compare([None] * 4, [.1, .2, .25, -.05]), 'NativeOnlyComplete')

    def test_numerical_disagreement_blocks_parity(self):
        self.assertEqual(parity.compare([.1, .2, .25, -.05], [.1, .2, .25, .05]), 'ValueMismatch')

    def test_partial_missing_is_not_complete_parity(self):
        self.assertEqual(parity.compare([None] * 4, [.1, None, .25, None]), 'BothIncomplete')

    def test_nonfinite_value_is_rejected(self):
        with self.assertRaises(ValueError):
            parity.compare([.1] * 4, [float('nan')] * 4)

    def test_native_missing_member_is_removed_before_support_count(self):
        months = [{'date': '2024-01-31', 'symbols': 'A|B', 'allOutcomesScreenPassed': 'True'}]
        ledger = [{'symbol': s, 'date': '2024-01-31', 'parityStatus': status}
                  for s, status in [('A', 'MatchedComplete'), ('B', 'PythonOnlyComplete')]]
        result = parity.native_support(months, ledger, {'A': 'One', 'B': 'Two'})
        self.assertEqual(result[0]['names'], 1)
        self.assertEqual(result[0]['symbols'], 'A')

    def test_future_quarantine_is_not_erased_by_native_filter(self):
        months = [{'date': '2024-01-31', 'symbols': 'A|B', 'allOutcomesScreenPassed': 'False'}]
        ledger = [{'symbol': s, 'date': '2024-01-31', 'parityStatus': status}
                  for s, status in [('A', 'MatchedComplete'), ('B', 'PythonOnlyComplete')]]
        result = parity.native_support(months, ledger, {'A': 'One', 'B': 'Two'})
        self.assertFalse(result[0]['allOutcomesScreenPassed'])


if __name__ == '__main__':
    unittest.main()
