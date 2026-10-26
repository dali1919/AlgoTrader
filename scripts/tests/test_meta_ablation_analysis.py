import importlib.util
from pathlib import Path
import unittest

spec=importlib.util.spec_from_file_location('ablation',Path(__file__).parents[1]/'analyze-meta-ablation.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)


class MetaAblationAnalysisTests(unittest.TestCase):
    def test_selection_audit_uses_inner_scores_and_maturity_only(self):
        proof={'Winner':'simple','InnerKnowledgeThrough':'2020-01-01T00:00:00+00:00','SelectionStart':'2020-02-01T00:00:00+00:00',
               'SelectionKnowledgeThrough':'2020-12-01T00:00:00+00:00','OuterStart':'2021-01-01T00:00:00+00:00',
               'Validation':{'simple':{'LogLoss':1.,'Brier':.5},'complex':{'LogLoss':1.1,'Brier':.4}}}
        m.verify_selection(proof)
        proof['Winner']='complex'
        with self.assertRaises(ValueError):m.verify_selection(proof)
        proof['Winner']='simple';proof['InnerKnowledgeThrough']=proof['SelectionStart']
        with self.assertRaises(ValueError):m.verify_selection(proof)

    def test_flatten_keeps_selected_identity_and_probability(self):
        row={'Selected':'pool','Symbol':'A','Forecasts':{'pool':[.2,.3,.5],'Selected':[.2,.3,.5]}}
        value=m.flatten(row)
        self.assertEqual(value['SelectedCandidate'],'pool')
        self.assertEqual(value['Selected'],[.2,.3,.5])
        self.assertEqual(row['Selected'],'pool')

if __name__=='__main__':unittest.main()
