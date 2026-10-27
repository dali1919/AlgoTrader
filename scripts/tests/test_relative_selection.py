import importlib.util
import pathlib
import unittest
import numpy as np

spec=importlib.util.spec_from_file_location('study',pathlib.Path(__file__).resolve().parents[1]/'compare-relative-selection.py')
study=importlib.util.module_from_spec(spec);spec.loader.exec_module(study)

class RelativeSelectionTests(unittest.TestCase):
    def test_tied_ranks_are_averaged(self):
        np.testing.assert_allclose(study.ranks([2,1,2]),[1.5,0,1.5])

    def test_constant_score_has_undefined_correlation(self):
        self.assertIsNone(study.spearman([1,1,1],[1,2,3]))
        self.assertAlmostEqual(study.spearman([3,2,1],[1,2,3]),-1)

    def test_whole_panel_is_quarantined_for_one_bad_future_outcome(self):
        rows=[{'symbol':'a','returnStatus':'ScopedCashDistributionCheckPassed'},{'symbol':'b','returnStatus':'Quarantined'}]
        self.assertFalse(study.panel_outcomes_qualified(rows))
        self.assertEqual(len(rows),2)

    def test_future_maturity_boundary_is_strict(self):
        rows=[{'date':'2023-09-30','exitSession':'2024-01-01'},{'date':'2023-08-31','exitSession':'2023-12-29'}]
        self.assertEqual(study.mature_rows(rows,'2024-01-01'),[rows[1]])

    def test_training_date_has_total_weight_one(self):
        rows=[{'date':'a'},{'date':'a'},{'date':'b'}]
        np.testing.assert_allclose(study.date_weights(rows),[.5,.5,1])

    def test_ridge_scaling_and_intercept_use_training_only(self):
        x=np.array([[1.,0],[2,0],[3,0]])
        model=study.fit_ridge(x,np.array([1.,2,3]),np.ones(3),.01)
        np.testing.assert_allclose(model['mean'],[2,0])
        np.testing.assert_allclose(model['scale'],[np.sqrt(2/3),1])
        self.assertAlmostEqual(model['intercept'],2)
        self.assertTrue(np.isfinite(study.ridge_predict(model,np.array([[1000.,0]]))).all())

    def test_relative_target_has_zero_mean_on_exact_panel(self):
        np.testing.assert_allclose(study.relative_target([.1,.2,.3]),[-.1,0,.1],atol=1e-15)

    def test_weighted_rank_repeats_issuer_clusters(self):
        self.assertAlmostEqual(study.spearman([1,2,3],[3,1,2],[2,1,1]),study.spearman([1,1,2,3],[3,3,1,2]))

    def test_month_blocks_keep_calendar_gaps(self):
        indices=study.block_indices(np.random.default_rng(19),30,3)
        self.assertEqual(len(indices),30)
        self.assertTrue(all(indices[i+1]==(indices[i]+1)%30 for i in range(0,30,3)))

    def test_simple_fundamental_rule_reverses_accruals(self):
        x=np.array([[1,1,1,-1],[1,1,1,1]])
        self.assertGreater(study.fundamental_score(x)[0],study.fundamental_score(x)[1])

    def test_lightgbm_roundtrip_with_real_native_training(self):
        import lightgbm as lgb
        x=np.tile(np.linspace(-1,1,400)[:,None],(1,8));y=x[:,0]
        params={'objective':'regression','verbosity':-1,'num_threads':1,'min_data_in_leaf':100,'num_leaves':3,'seed':1919}
        model=lgb.train(params,lgb.Dataset(x,label=y),num_boost_round=4)
        restored=lgb.Booster(model_str=model.model_to_string())
        np.testing.assert_allclose(model.predict(x),restored.predict(x),atol=0,rtol=0)
        self.assertGreater(np.std(model.predict(x)),0)

if __name__=='__main__':unittest.main()
