import importlib.util
from pathlib import Path
import unittest

spec=importlib.util.spec_from_file_location('compare',Path(__file__).parents[1]/'compare-coverage-experiments.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)


class CoverageComparisonTests(unittest.TestCase):
    def row(self,symbol,label=0):
        fields=('Technical','Fundamental','Macro','TwoExperts','ThreeExperts','Uniform','FittingPrior','EqualTFM','SelectedTFM','NativeLogisticTF','TechnicalRaw','NativeTrainingPrior')
        return dict(Symbol=symbol,DecisionAt='2024-01-01',Fold='f',Class=label,**{field:[.5,.3,.2] for field in fields})

    def test_added_issuer_does_not_change_common_comparison(self):
        result=m.compare([self.row('A')],[self.row('A'),self.row('B')],{'A','B'})
        self.assertEqual(result['AddedRows'],1)
        self.assertEqual(result['CommonRows'],1)
        self.assertEqual(result['TechnicalMaximumDifferenceOnCommonRows'],0)
        self.assertEqual(result['CommonMetrics']['ThreeExperts']['Before'],result['CommonMetrics']['ThreeExperts']['After'])

    def test_changed_labels_are_rejected(self):
        with self.assertRaises(ValueError):m.compare([self.row('A')],[self.row('A',1)],{'A'})

if __name__=='__main__':unittest.main()
