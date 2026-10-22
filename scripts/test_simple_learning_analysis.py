import unittest
from simple_learning_analysis import summarize, compare_paired


class SimpleAnalysisTests(unittest.TestCase):
    def test_seed_repetitions_do_not_inflate_primary_sample(self):
        rows = []
        for seed in [1919, 2027, 42]:
            rows.append({'Horizon': 'Short', 'Reserved': False, 'Variant': 'Tuned', 'Seed': seed,
                         'Cohort': 'Development', 'Class': 1, 'Raw': [.2, .8], 'Calibrated': [.2, .8],
                         'Selected': [.2, .8], 'Reference': [.5, .5], 'Symbol': 'A', 'AsOf': '2025-01-01',
                         'Fold': 'f', 'HorizonSessions': 5})
        primary, sensitivity = summarize(rows)
        raw = next(row for row in primary if row['probability'] == 'Raw')
        self.assertEqual(raw['rows'], 1)
        self.assertEqual(len(sensitivity), 3)

    def test_paired_results_require_identical_asset_dates(self):
        row = {'Horizon': 'Short', 'Reserved': False, 'Seed': 1919, 'Cohort': 'Development', 'Class': 1,
               'Raw': [.2, .8], 'Calibrated': [.2, .8], 'Selected': [.2, .8], 'Reference': [.5, .5],
               'Symbol': 'A', 'AsOf': '2025-01-01', 'Fold': 'f', 'HorizonSessions': 5}
        rows = [dict(row, Variant='Tuned'), dict(row, Variant='FixedConverged', AsOf='2025-01-02')]
        with self.assertRaises(ValueError):
            compare_paired(rows)


if __name__ == '__main__':
    unittest.main()
