import copy
import importlib.util
import json
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / 'forward_validation_audit.py'
spec = importlib.util.spec_from_file_location('forward_validation_audit', SCRIPT)
audit = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = audit
spec.loader.exec_module(audit)


class ForwardValidationAuditTests(unittest.TestCase):
    def test_binary_metrics_majority_prediction_exposes_balanced_failure(self):
        result = audit.binary_metrics([1, 1, 1, 0], [1, 1, 1, 1])
        self.assertEqual(result['Accuracy'], .75)
        self.assertEqual(result['BalancedAccuracy'], .5)
        self.assertEqual(result['Recall'], [0, 1])

    def test_binary_metrics_one_missing_class_does_not_claim_balanced_success(self):
        self.assertIsNone(audit.binary_metrics([1, 1], [1, 1])['BalancedAccuracy'])

    def test_probability_metrics_rejects_invalid_probability(self):
        for values in ([1.1], [float('nan')], [-.1]):
            with self.assertRaises(ValueError):
                audit.binary_metrics([1], probabilities=values)

    def test_calibration_includes_probability_one_in_last_bin(self):
        bins = audit.calibration([0, 1], [0, 1])
        self.assertEqual(sum(row['Count'] for row in bins), 2)
        self.assertEqual(bins[-1]['ObservedFrequency'], 1)

    def test_sign_target_keeps_small_neutral_moves_and_excludes_exact_zero(self):
        self.assertEqual(audit.binary_target(.00001), 1)
        self.assertEqual(audit.binary_target(-.00001), 0)
        self.assertIsNone(audit.binary_target(0))

    def test_binary_fit_future_outcome_perturbation_does_not_change_past_fit(self):
        rows = self.observations()
        first = audit.fit_binary(rows, self.fold(), 'Momentum', self.options())
        changed = copy.deepcopy(rows)
        changed[-1]['ForwardLogReturn'] = -100
        second = audit.fit_binary(changed, self.fold(), 'Momentum', self.options())
        self.assertEqual(first, second)
        self.assertEqual(first['TrainingCount'], 2)

    def test_binary_fit_exact_knowledge_boundary_is_excluded(self):
        result = audit.fit_binary(self.observations(), self.fold(), 'Momentum', self.options())
        self.assertEqual(result['TrainingCount'], 2)
        self.assertEqual(result['Assets']['A'], [2, 1])

    def test_binary_projection_uses_true_sign_counts_and_hierarchical_shrinkage(self):
        model = audit.fit_binary(self.observations(), self.fold(), 'Momentum', self.options())
        probability, support = audit.project_binary(model, self.observations()[0])
        self.assertAlmostEqual(probability, .5)
        self.assertEqual(support, 2)

    def test_binary_projection_missing_feature_falls_back_to_asset_prior(self):
        model = audit.fit_binary(self.observations(), self.fold(), 'Momentum', self.options())
        row = dict(self.observations()[0], MomentumScore=None)
        probability, support = audit.project_binary(model, row)
        self.assertEqual(probability, .5)
        self.assertEqual(support, 0)

    def test_bootstrap_groups_assets_by_date_and_is_deterministic(self):
        first = audit.block_interval(['a', 'a', 'b', 'b'], [.2, .2, .2, .2], 2, 50)
        second = audit.block_interval(['a', 'a', 'b', 'b'], [.2, .2, .2, .2], 2, 50)
        self.assertEqual(first, second)
        self.assertEqual(first['Difference95'], [.2, .2])

    def test_selective_empty_mask_reports_zero_coverage_without_fake_accuracy(self):
        result = audit.selective_metrics([1], [.51], [True], .7)
        self.assertEqual(result['Coverage'], 0)
        self.assertIsNone(result['Metrics']['Accuracy'])

    def test_primary_verdict_never_promotes_inspected_development_history(self):
        self.assertEqual(audit.predictive_status(True), 'NotEstablished')

    def test_feature_bins_match_production_at_all_boundaries(self):
        for value, expected in [(-.6, '1'), (-.2, '2'), (.2, '2'), (.6, '3')]:
            self.assertEqual(audit.feature_key({'MomentumScore': value, 'CoreFactorsAvailable': True}, 'Momentum'), expected)

    def test_binary_fit_timezone_offsets_use_instants_instead_of_text_order(self):
        rows = self.observations()[:1]
        rows[0]['AsOf'] = '2020-01-01T00:00:00+00:00'
        rows[0]['OutcomeKnownAt'] = '2020-01-09T01:00:00+02:00'
        fold = {'TrainingAsOf': '2020-01-10T00:00:00+00:00',
                'KnowledgeLimits': {'A': '2020-01-09T00:00:00+00:00'}}
        result = audit.fit_binary(rows, fold, 'Momentum', self.options())
        self.assertEqual(result['TrainingCount'], 1)

    def test_campaign_loader_rejects_target_horizon_model_and_duplicate_mutations(self):
        for mutation in ['return', 'horizon', 'model', 'duplicate']:
            with self.subTest(mutation=mutation), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                self.write_campaign(root)
                path = root / 'output/predictions.jsonl'
                row = json.loads(path.read_text())
                if mutation == 'return':
                    row['ForwardLogReturn'] = -.01
                elif mutation == 'horizon':
                    row['Projection']['HorizonSessions'] = 4
                elif mutation == 'model':
                    row['Projection']['ModelId'] = 'other'
                path.write_text(json.dumps(row) + '\n' + (json.dumps(row) if mutation == 'duplicate' else ''))
                with self.assertRaises(ValueError):
                    audit.load_campaign(root)

    def test_campaign_loader_accepts_independently_known_small_fixture(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self.write_campaign(root)
            request, rows, _, _ = audit.load_campaign(root)
            self.assertEqual(len(rows), 1)
            self.assertEqual(len(request['Sessions']['A']), 6)

    def test_selective_metrics_compares_baseline_on_identical_selected_cases(self):
        result = audit.selective_metrics([1, 0], [.8, .51], [True, True], .7, [.6, .4])
        self.assertEqual(result['Metrics']['Count'], 1)
        self.assertEqual(result['PastAssetFrequencySameSubset']['Count'], 1)
        self.assertEqual(result['AlwaysUpSameSubset']['Accuracy'], 1)

    @staticmethod
    def write_campaign(root):
        (root / 'data').mkdir()
        (root / 'output').mkdir()
        sessions = [f'2020-01-{day:02d}T23:59:59+00:00' for day in range(1, 7)]
        source = {'AssetId': 'A', 'AsOf': sessions[0], 'OutcomeKnownAt': sessions[-1],
                  'ForwardLogReturn': .02, 'Outcome': 2, 'LogHalfWidth': .01}
        fold = {'Id': 'fold', 'TrainingAsOf': '2019-12-31T00:00:00+00:00',
                'KnowledgeLimits': {'A': '2019-12-30T00:00:00+00:00'},
                'EvaluationKeys': [{'AssetId': 'A', 'AsOf': sessions[0]}]}
        request = {'Observations': [source], 'Folds': [fold], 'Sessions': {'A': sessions},
                   'Options': {'ProtocolFingerprint': 'frozen'}}
        prediction = dict(source, Symbol='A', SelectedFeature='Momentum',
                          Projection={'ProtocolFingerprint': 'frozen', 'HorizonSessions': 5,
                                      'Probabilities': [.2, .3, .5], 'ModelId': 'identity'})
        (root / 'data/campaign-request.json').write_text(json.dumps(request))
        (root / 'output/predictions.jsonl').write_text(json.dumps(prediction))
        (root / 'output/selection.json').write_text(json.dumps([{'Fold': 'fold', 'SelectedFeature': 'Momentum'}]))
        (root / 'output/fold.Momentum.model.json').write_text(json.dumps({'Id': 'identity'}))

    @staticmethod
    def options():
        return {'AssetPriorStrength': 100, 'BinPriorStrength': 50}

    @staticmethod
    def fold():
        return {'TrainingAsOf': '2020-01-10', 'KnowledgeLimits': {'A': '2020-01-09'}}

    @staticmethod
    def observations():
        return [
            {'AssetId': 'A', 'AsOf': '2020-01-01', 'OutcomeKnownAt': '2020-01-06',
             'ForwardLogReturn': .001, 'MomentumScore': .3, 'CoreFactorsAvailable': True},
            {'AssetId': 'A', 'AsOf': '2020-01-02', 'OutcomeKnownAt': '2020-01-07',
             'ForwardLogReturn': -.001, 'MomentumScore': .3, 'CoreFactorsAvailable': True},
            {'AssetId': 'A', 'AsOf': '2020-01-03', 'OutcomeKnownAt': '2020-01-09',
             'ForwardLogReturn': 1, 'MomentumScore': .3, 'CoreFactorsAvailable': True},
        ]


if __name__ == '__main__':
    unittest.main()
