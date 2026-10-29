"""Financial evidence gates for the manual real-provider qualification."""
import importlib.util
import math
from pathlib import Path
import unittest

SCRIPT = Path(__file__).resolve().parents[1] / 'qualify-native-technical.py'
SPEC = importlib.util.spec_from_file_location('native_qualification', SCRIPT)
Q = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(Q)


class NativeQualificationTests(unittest.TestCase):
    def prediction(self):
        return {'request': {'requestId': 'r', 'modelArtifactId': 'a'}, 'requestId': 'r',
                'modelArtifactId': 'a', 'modelTrainingTemporalMode': 'HistoricalReconstruction',
                'usage': 'ResearchOnly', 'input': {'temporalMode': 'StrictObservedAsOf',
                'sources': [{'adjustment': 'SplitAdjusted', 'recordedAtUtc': '2026-10-29T10:00:00Z'}]},
                'features': {'features': [0.0] * 50}, 'forecast': {
                'predictiveValidation': 'NotEstablished', 'horizons': [
                    {'horizonSessions': h, 'probabilities': {c: .2 for c in Q.CLASSES}}
                    for h in (5, 63, 252)]}}

    def test_validate_prediction_complete_unpromoted_bundle_passes(self):
        Q.validate_prediction(self.prediction(), 'a', 'r', '2026-10-29T11:00:00Z')

    def test_validate_prediction_missing_horizon_or_class_refuses(self):
        for kind in ('horizon', 'class'):
            p = self.prediction()
            if kind == 'horizon':
                p['forecast']['horizons'].pop()
            else:
                p['forecast']['horizons'][0]['probabilities'].pop(Q.CLASSES[0])
            with self.assertRaises(Q.QualificationError):
                Q.validate_prediction(p, 'a', 'r', '2026-10-29T11:00:00Z')

    def test_validate_prediction_nonfinite_feature_or_probability_refuses(self):
        for field in ('feature', 'probability'):
            p = self.prediction()
            if field == 'feature':
                p['features']['features'][0] = math.nan
            else:
                p['forecast']['horizons'][0]['probabilities'][Q.CLASSES[0]] = math.inf
            with self.assertRaises(Q.QualificationError):
                Q.validate_prediction(p, 'a', 'r', '2026-10-29T11:00:00Z')

    def test_validate_prediction_source_after_decision_refuses(self):
        with self.assertRaises(Q.QualificationError):
            Q.validate_prediction(self.prediction(), 'a', 'r', '2026-10-29T09:00:00Z')

    def test_validate_prediction_wrong_model_or_promoted_claim_refuses(self):
        for field in ('modelArtifactId', 'usage'):
            p = self.prediction()
            p[field] = 'incorrect'
            with self.assertRaises(Q.QualificationError):
                Q.validate_prediction(p, 'a', 'r', '2026-10-29T11:00:00Z')

    def test_acceptance_retained_capture_never_qualifies_fresh_collection(self):
        report = {'mode': 'retained', 'checks': [{'passed': True}], 'blockers': []}
        self.assertFalse(Q.is_qualified(report))

    def test_acceptance_failed_check_or_blocker_cannot_pass(self):
        for report in ({'mode': 'live', 'checks': [{'passed': False}], 'blockers': []},
                       {'mode': 'live', 'checks': [{'passed': True}], 'blockers': ['missing']},
                       {'mode': 'live', 'checks': [], 'blockers': []}):
            self.assertFalse(Q.is_qualified(report))

    def test_save_secret_response_does_not_write_bytes(self):
        import tempfile
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'response.json'
            with self.assertRaises(Q.QualificationError):
                Q.save_json(path, {'provider': 'secret-value'}, ['secret-value'])
            self.assertFalse(path.exists())
