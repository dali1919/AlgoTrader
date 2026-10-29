import importlib.util
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

SPEC = importlib.util.spec_from_file_location('prospective', Path(__file__).parents[1] / 'analyze-native-prospective.py')
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class ProspectiveAuditTests(unittest.TestCase):
    def snapshot(self, count=126):
        start = datetime(2027, 1, 1, 20, tzinfo=timezone.utc)
        schedule, panels, outcomes = [], [], []
        symbols = [f'A{i}' for i in range(16)]
        iso = lambda at: at.isoformat()
        for index in range(126):
            date = (start + timedelta(days=index)).date().isoformat()
            schedule.append(dict(session=date, labelClose=iso(start + timedelta(days=index + 5)),
                                 status='MatureScored' if index < count else 'Immature'))
            if index < count:
                predictions, sources = [], []
                for symbol in symbols:
                    predictions.append(dict(request={'symbol': symbol}, forecast={'horizons': [
                        {'probabilities': dict(zip(MODULE.CLASSES, [.05, .05, .8, .05, .05]))}]},
                        input={'series': {'bars': [{'session': date, 'open': 100, 'close': 100}]}}))
                    bars = [{'session': date, 'open': 100, 'close': 100}]
                    bars += [dict(session=(start + timedelta(days=index + day)).date().isoformat(),
                                  open=100, close=100) for day in range(1, 6)]
                    sources.append(dict(series={'symbol': symbol, 'bars': bars}, sha256='test'))
                panels.append(dict(session=date, predictions=predictions, frequency=[[.2]*5 for _ in symbols],
                                   momentum=[[.2]*5 for _ in symbols]))
                outcomes.append(dict(session=date, labels=[2]*16, netReturns=[-.002]*16,
                                     recordedAt=iso(start + timedelta(days=index + 6)), sources=sources))
        return dict(asOf=iso(start + timedelta(days=140)), schedule=schedule, panels=panels, outcomes=outcomes,
                    predictiveValidation='NotEstablished', usage='ResearchOnly')

    def test_final_complete_positive_panel_passes_replication_without_promotion(self):
        report = MODULE.analyze(self.snapshot())
        self.assertEqual(report['status'], 'ProspectiveReplicationGatePass')
        self.assertEqual(report['predictiveValidation'], 'NotEstablished')
        for reference in report['references'].values():
            self.assertEqual(reference['logLossGainInterval']['seed'], 1919)
            self.assertEqual(reference['logLossGainInterval']['perComparisonAlpha'], .025)
            self.assertEqual(reference['positiveStabilityBlocks'], 3)

    def test_63_checkpoint_is_descriptive_without_interval_or_gate(self):
        snapshot = self.snapshot(63)
        snapshot['asOf'] = snapshot['schedule'][62]['labelClose']
        report = MODULE.analyze(snapshot)
        self.assertEqual(report['status'], 'DescriptiveCheckpoint63')
        self.assertNotIn('logLossGainInterval', report['references']['momentum'])

    def test_before_checkpoint_reports_counts_only(self):
        snapshot = self.snapshot(10)
        snapshot['asOf'] = snapshot['schedule'][9]['labelClose']
        report = MODULE.analyze(snapshot)
        self.assertEqual(report['status'], 'AwaitingCheckpoint63')
        self.assertNotIn('references', report)

    def test_missed_final_date_refuses_inference_instead_of_complete_case_selection(self):
        snapshot = self.snapshot()
        snapshot['schedule'][2]['status'] = 'Missed'
        snapshot['panels'].pop(2)
        snapshot['outcomes'].pop(2)
        report = MODULE.analyze(snapshot)
        self.assertEqual(report['status'], 'IncompleteCoverage')
        self.assertNotIn('references', report)

    def test_duplicate_or_missing_asset_is_refused(self):
        snapshot = self.snapshot()
        snapshot['panels'][5]['predictions'][0]['request']['symbol'] = 'A1'
        with self.assertRaises(MODULE.AuditError):
            MODULE.analyze(snapshot)

    def test_changed_target_or_mature_label_is_refused(self):
        for field in ['labels', 'netReturns']:
            snapshot = self.snapshot()
            snapshot['outcomes'][5][field][0] = 0
            with self.assertRaises(MODULE.AuditError):
                MODULE.analyze(snapshot)

    def test_invalid_probability_is_refused(self):
        snapshot = self.snapshot()
        snapshot['panels'][0]['predictions'][0]['forecast']['horizons'][0]['probabilities']['Neutral'] = 1
        with self.assertRaises(MODULE.AuditError):
            MODULE.analyze(snapshot)

    def test_final_disadvantage_does_not_pass(self):
        snapshot = self.snapshot()
        for panel in snapshot['panels']:
            panel['momentum'] = [[.01, .01, .96, .01, .01]]*16
        self.assertEqual(MODULE.analyze(snapshot)['status'], 'ProspectiveReplicationGateNotPassed')
