import importlib.util
from pathlib import Path
import unittest

SPEC = importlib.util.spec_from_file_location('diagnostic', Path(__file__).parents[1] / 'analyze-complementarity.py')
m = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(m)


class ComplementarityTests(unittest.TestCase):
    def row(self, date, label, symbol='A'):
        return {'Input': {'Technical': {'Symbol': symbol, 'DecisionAt': date, 'KnowledgeThrough': '2019-01-01', 'Probabilities': [.8,.1,.1]},
                          'Fundamental': {'Probabilities': [.1,.8,.1], 'KnowledgeThrough': '2019-01-01'},
                          'Macro': {'Probabilities': [.1,.1,.8], 'KnowledgeThrough': '2019-01-01'}, 'Origin': 'OutOfSample'},
                'Class': label, 'LabelAvailableAt': date + 'T23:00:00+00:00'}

    def test_prior_weights_dates_and_purges_boundary_labels(self):
        rows = [self.row('2020-01-01', 0), self.row('2020-01-01', 0, 'B'), self.row('2020-01-02', 1),
                self.row('2020-02-01', 2), self.row('2020-03-01', 1)]
        rows[3]['LabelAvailableAt'] = '2020-03-01T00:00:00+00:00'
        result = m.fit_references(rows, '2020-03-01T00:00:00+00:00', '2021-01-01T00:00:00+00:00', {'A','B'})
        self.assertEqual(result['FittingRows'], 3)
        self.assertEqual(result['Prior'], [.4,.4,.2])
        self.assertEqual(result['Weights']['SelectedTF'], [0,1,0])

    def test_external_or_future_or_duplicate_oof_rows_rejected(self):
        rows = [self.row('2020-01-01',0), self.row('2020-03-01',1)]
        for invalid in [rows + [self.row('2020-01-01',0)], rows + [self.row('2020-01-02',0,'external')], rows + [self.row('2022-01-01',0)]]:
            with self.assertRaises(ValueError):
                m.fit_references(invalid, '2020-02-01', '2021-01-01', {'A'})

    def test_selected_mixture_uses_calibration_not_evaluation(self):
        rows = [self.row('2020-01-01',0), self.row('2020-03-01',1)]
        fit = m.fit_references(rows, '2020-02-01', '2021-01-01', {'A'})
        self.assertEqual(m.mix([[.8,.1,.1],[.1,.8,.1],[.1,.1,.8]], fit['Weights']['SelectedTF']), [.1,.8,.1])

    def test_fitting_prior_and_weights_ignore_purged_outcomes(self):
        rows = [self.row('2020-01-01',0), self.row('2020-02-01',2), self.row('2020-03-01',1)]
        rows[1]['LabelAvailableAt']='2020-03-01T00:00:00+00:00'
        original=m.fit_references(rows,'2020-03-01','2021-01-01',{'A'})
        rows[1]['Class']=0
        changed=m.fit_references(rows,'2020-03-01','2021-01-01',{'A'})
        self.assertEqual(original,changed)

    def test_constant_series_correlation_is_unavailable(self):
        self.assertIsNone(m.correlation([1,1,1],[1,2,3]))
        self.assertAlmostEqual(m.correlation([1,2,3],[2,4,6]),1)

    def test_disagreement_and_complementary_errors(self):
        rows=[{'DecisionAt':'2020-01-01','Fold':'f','Class':0,'T':[.8,.1,.1],'F':[.1,.8,.1]},
              {'DecisionAt':'2020-01-02','Fold':'f','Class':1,'T':[.8,.1,.1],'F':[.1,.8,.1]}]
        result=m.pair_diagnostic(rows,'T','F')
        self.assertEqual(result['TopClassDisagreement'],1)
        self.assertEqual(result['LeftWrongRightCorrect'],.5)
        self.assertEqual(result['RightWrongLeftCorrect'],.5)

if __name__=='__main__': unittest.main()
