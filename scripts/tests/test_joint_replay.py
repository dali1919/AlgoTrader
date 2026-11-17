import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import subprocess

source = Path(__file__).resolve().parents[1] / 'replay-joint-admission.py'
spec = importlib.util.spec_from_file_location('joint_replay', source)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class JointReplayControls(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.policy = self.root / 'policy.json'
        self.policy.write_text('{}')
        self.job = {'id': 'fixture', 'symbols': ['TEST'], 'policy': str(self.policy),
                    'sha256': hashlib.sha256(self.policy.read_bytes()).hexdigest()}

    def tearDown(self):
        self.temp.cleanup()

    def test_tampered_policy_cannot_start_native_process(self):
        self.policy.write_text('{"changed":true}')
        with patch.object(module.subprocess, 'run') as process:
            result = module.replay(self.job, self.root, 'dotnet', 'runner.dll')
        self.assertEqual(result['status'], 'BlockedPolicyHashMismatch')
        process.assert_not_called()

    def test_native_rejection_is_a_visible_disposition(self):
        with patch.object(module.subprocess, 'run', return_value=subprocess.CompletedProcess([], 1, '', 'identity unresolved')):
            result = module.replay(self.job, self.root, 'dotnet', 'runner.dll')
        self.assertEqual(result['status'], 'BlockedNativeAdmission')
        self.assertIn('identity unresolved', result['reason'])

    def test_timeout_does_not_hide_the_issuer(self):
        with patch.object(module.subprocess, 'run', side_effect=subprocess.TimeoutExpired('native', 600)):
            result = module.replay(self.job, self.root, 'dotnet', 'runner.dll')
        self.assertEqual(result['status'], 'BlockedReplayExecution')
        self.assertEqual(result['symbols'], ['TEST'])

    def test_export_hash_mismatch_blocks_success(self):
        output = self.root / self.job['id']
        output.mkdir()
        (output / 'training-63.jsonl').write_text('tampered')
        files = {'training-63.jsonl': '0' * 64}
        for name in ['inference-63.jsonl', 'training-252.jsonl', 'inference-252.jsonl']:
            (output / name).write_text('')
            files[name] = hashlib.sha256(b'').hexdigest()
        (output / 'admission.json').write_text(json.dumps({'Files': files,
            'PolicySha256': self.job['sha256'], 'FundamentalProfile': 'Corporate-Compact-v2',
            'Inventory': [{'Symbol': 'TEST'}]}))
        with patch.object(module.subprocess, 'run', return_value=subprocess.CompletedProcess([], 0, '', '')):
            result = module.replay(self.job, self.root, 'dotnet', 'runner.dll')
        self.assertEqual(result['status'], 'BlockedReplayExecution')
        self.assertIn('hash mismatch', result['reason'])

    def test_success_without_bound_policy_or_exports_is_not_admission(self):
        output = self.root / self.job['id']
        output.mkdir()
        (output / 'admission.json').write_text(json.dumps({'Files': {}, 'FundamentalProfile': 'Unknown',
            'Inventory': [], 'PolicySha256': '0' * 64}))
        with patch.object(module.subprocess, 'run', return_value=subprocess.CompletedProcess([], 0, '', '')):
            result = module.replay(self.job, self.root, 'dotnet', 'runner.dll')
        self.assertEqual(result['status'], 'BlockedReplayExecution')


if __name__ == '__main__':
    unittest.main()
