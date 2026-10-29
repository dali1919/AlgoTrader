import importlib.util
import unittest
from copy import deepcopy
from datetime import datetime, timedelta, timezone
from pathlib import Path

SPEC = importlib.util.spec_from_file_location('native_fundamental', Path(__file__).parents[1] / 'analyze-native-fundamental.py')
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class CorporateAuditTests(unittest.TestCase):
    def rows(self, dates=80):
        observations, baseline = [], []
        start = datetime(2025, 1, 1, 20, tzinfo=timezone.utc)
        distribution = lambda p: [(1-p)/4, (1-p)/4, p, (1-p)/4, (1-p)/4]
        for day in range(dates):
            for asset in range(16):
                at = start + timedelta(days=day)
                row = dict(symbol=f'A{asset}', asOf=at.isoformat(), labelEndAt=(at+timedelta(days=5)).isoformat(),
                           **{'class': 2}, fold=str(day//10), snapshotId='snapshot', sourceSha256='source', nativeModelId='native',
                           technical=distribution(.5), technicalAvailability=distribution(.55), corporate=distribution(.2),
                           combined=distribution(.6), frequency=distribution(.2), momentum=distribution(.3))
                observations.append(row)
                baseline.append(dict(symbol=row['symbol'], asOf=row['asOf'], labelEndAt=row['labelEndAt'], **{'class': 2},
                                     modelId='native', featureSourceSha256='source', probabilities=row['technical'],
                                     frequencyProbabilities=row['frequency'], momentumProbabilities=row['momentum']))
        return observations, baseline

    def test_complete_incremental_signal_passes_both_controls_without_promotion(self):
        rows, baseline = self.rows()
        result = MODULE.analyze(rows, baseline)
        self.assertEqual(result['status'], 'ExploratoryIncrementalGatePass')
        self.assertEqual(result['predictiveValidation'], 'NotEstablished')
        for values in result['primaryComparisons'].values():
            self.assertEqual(values['interval']['seed'], 1919)
            self.assertEqual(values['interval']['perComparisonAlpha'], .025)

    def test_numeric_fundamentals_must_beat_availability_control(self):
        rows, baseline = self.rows()
        for row in rows:
            row['combined'] = row['technicalAvailability']
        self.assertEqual(MODULE.analyze(rows, baseline)['status'], 'NoEstablishedIncrementalEvidence')

    def test_native_control_probability_tampering_is_refused(self):
        rows, baseline = self.rows()
        rows[0]['technical'] = [.2]*5
        with self.assertRaises(MODULE.AuditError): MODULE.analyze(rows, baseline)

    def test_missing_or_duplicate_asset_is_refused(self):
        rows, baseline = self.rows()
        for changed in [rows[1:], rows+[deepcopy(rows[0])]]:
            with self.assertRaises(MODULE.AuditError): MODULE.analyze(changed, baseline)

    def test_changed_model_or_class_is_refused(self):
        for key, value in [('nativeModelId', 'wrong'), ('class', 4), ('sourceSha256', 'wrong')]:
            rows, baseline = self.rows()
            rows[0][key] = value
            with self.assertRaises(MODULE.AuditError): MODULE.analyze(rows, baseline)

    def test_invalid_combined_probabilities_are_refused(self):
        rows, baseline = self.rows()
        rows[0]['combined'] = [1]*5
        with self.assertRaises(MODULE.AuditError): MODULE.analyze(rows, baseline)

    def test_insufficient_independent_dates_cannot_pass(self):
        rows, baseline = self.rows(20)
        self.assertEqual(MODULE.analyze(rows, baseline)['status'], 'InsufficientIndependentHistory')

    def test_native_replay_metric_disagreement_is_refused(self):
        rows, baseline = self.rows()
        report = MODULE.analyze(rows, baseline)
        native = dict(status='Verified', verifiedObservationsPerVariant=len(rows), maximumProbabilityError=0,
                      metrics={name[0].upper()+name[1:]: report['metrics'][name] for name in ['technical','technicalAvailability','corporate','combined']})
        MODULE.verify_replay(report, native)
        native['metrics']['Combined'] = dict(logLoss=999, brier=0)
        with self.assertRaises(MODULE.AuditError): MODULE.verify_replay(report, native)
