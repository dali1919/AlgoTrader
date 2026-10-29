import importlib.util
from pathlib import Path
import unittest
import numpy as np

SPEC = importlib.util.spec_from_file_location('native_wf', Path(__file__).parents[1] / 'analyze-native-walk-forward.py')
W = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(W)


class NativeWalkForwardTests(unittest.TestCase):
    def test_scores_exact_multiclass_brier(self):
        ll, brier = W.scores(np.array([[.1, .2, .3, .2, .2]]), np.array([2]))
        self.assertAlmostEqual(ll[0], -np.log(.3))
        self.assertAlmostEqual(brier[0], .62)

    def test_scores_invalid_probability_refuses(self):
        with self.assertRaises(W.AuditError):
            W.scores(np.array([[.1, .2, .3, .2, .3]]), np.array([2]))

    def test_uncertainty_short_history_has_no_interval(self):
        result = W.block_interval(np.ones(100), 63, 5000, 1919, .05 / 12)
        self.assertEqual(result['status'], 'InsufficientIndependentHistory')
        self.assertNotIn('lower', result)

    def test_uncertainty_constant_paired_improvement_keeps_value(self):
        result = W.block_interval(np.ones(100), 20, 50, 1919, .05 / 12)
        self.assertEqual(result['lower'], 1)
        self.assertEqual(result['upper'], 1)

    def test_uncertainty_same_seed_is_reproducible(self):
        x = np.linspace(-1, 2, 100)
        self.assertEqual(W.block_interval(x, 20, 50, 1919, .05 / 12),
                         W.block_interval(x, 20, 50, 1919, .05 / 12))

    def test_date_pairing_missing_asset_refuses(self):
        with self.assertRaises(W.AuditError):
            W.date_means(['d', 'd'], ['A', 'A'], np.array([1., 2.]), ['A', 'B'])

    def test_date_pairing_preserves_cross_section(self):
        dates, values = W.date_means(['a', 'b', 'a', 'b'], ['A', 'A', 'B', 'B'],
                                     np.array([1., 2., 3., 4.]), ['A', 'B'])
        self.assertEqual(dates, ['a', 'b'])
        np.testing.assert_allclose(values, [2, 3])

    def test_classes_upper_inclusive_edges(self):
        self.assertEqual(W.classify(-.03, [-.03, -.01, .01, .03]), 0)
        self.assertEqual(W.classify(.03, [-.03, -.01, .01, .03]), 3)

    def test_momentum_float32_edges_match_native_features(self):
        self.assertEqual(W.bucket(np.float32(-.02)), 0)
        self.assertEqual(W.bucket(np.float32(.02)), 2)

    def test_calibration_perfect_forecasts_zero_error(self):
        p = np.eye(5)
        result = W.calibration(p, np.arange(5))
        self.assertEqual(result['macroEce'], 0)

    def test_model_binding_wrong_artifact_refuses(self):
        row = {'modelId': 'wrong', 'trainingKnowledgeThrough': 'a', 'calibrationKnowledgeThrough': 'b'}
        model = {'id': 'expected', 'trainingKnowledgeThrough': 'a', 'calibrationKnowledgeThrough': 'b'}
        with self.assertRaises(W.AuditError):
            W.bind_model(row, model)

    def test_native_metric_audit_detects_wrong_loss(self):
        import json
        import tempfile
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            native = [{'horizon': 'Short', 'algorithm': 0, 'fold': 'f', 'modelId': 'm', 'rows': 1,
                       'logLoss': -float(np.log(.3)) + .01, 'brierScore': .62,
                       'baselineLogLoss': -float(np.log(.2)), 'baselineBrierScore': .8}]
            (root / 'native-evaluation.json').write_text(json.dumps(native))
            rows = [{'horizon': 'Short', 'algorithm': 'LogisticRegression', 'fold': 'f', 'modelId': 'm', 'class': 2,
                     'probabilities': [.1, .2, .3, .2, .2], 'frequencyProbabilities': [.2] * 5}]
            with self.assertRaises(W.AuditError):
                W.native_metric_audit(root, rows)

    def test_summarize_preserves_exact_registered_seed(self):
        import json
        import tempfile
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            rows = [{'symbol': 'A', 'asOf': str(i), 'class': i, 'horizon': 'Short',
                     'algorithm': 'LogisticRegression', 'fold': 'f',
                     'probabilities': [.6 if j == i else .1 for j in range(5)],
                     'frequencyProbabilities': [.2] * 5, 'momentumProbabilities': [.2] * 5}
                    for i in range(4)]
            (root / 'observations.jsonl').write_text('\n'.join(json.dumps(r) for r in rows))
            protocol = {'id': 'test', 'symbols': ['A'], 'horizons': [{'name': 'Short', 'blockSessions': 1}],
                        'uncertainty': {'draws': 50, 'seed': 1919, 'familyAlpha': .05, 'familyComparisons': 12}}
            with patch.object(W, 'audit', return_value=({'status': 'Passed'}, [{'id': 'Short-f-LogisticRegression', 'status': 'Evaluated'}])), \
                 patch.object(W, 'native_metric_audit', return_value={'status': 'Passed'}):
                report = W.summarize(root, protocol, root / 'report')
            for comparison in report['results'][0]['comparisons'].values():
                self.assertEqual(comparison['interval']['seed'], 1919)
