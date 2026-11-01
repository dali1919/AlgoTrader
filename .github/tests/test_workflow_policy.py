"""Guard CI cost controls without changing production acceptance criteria."""
import unittest
import hashlib
import json
from pathlib import Path

import yaml


ROOT = Path(__file__).resolve().parents[2]


def workflows():
    return [(path, yaml.load(path.read_text(), Loader=yaml.BaseLoader))
            for path in sorted((ROOT / '.github/workflows').glob('*.yml'))]


class WorkflowPolicyTests(unittest.TestCase):
    def test_retained_integrity_report_binds_current_main_workflow(self):
        report = json.loads((ROOT / 'docs/certification/LOT2_INTEGRITY.json').read_text())
        digest = hashlib.sha256((ROOT / '.github/workflows/ci.yml').read_bytes()).hexdigest()
        self.assertEqual(digest, report['FileHashes']['.github/workflows/ci.yml'])

    def test_branch_pushes_do_not_duplicate_pull_request_runs(self):
        for path, workflow in workflows():
            with self.subTest(workflow=path.name):
                events = workflow['on']
                if 'push' in events:
                    self.assertEqual(['master'], events['push']['branches'])
                self.assertIn('workflow_dispatch', events)

    def test_superseded_runs_cancel_only_within_the_same_workflow_and_ref(self):
        for path, workflow in workflows():
            with self.subTest(workflow=path.name):
                concurrency = workflow['concurrency']
                self.assertEqual('true', concurrency['cancel-in-progress'])
                self.assertIn('github.workflow', concurrency['group'])
                self.assertIn('github.event_name', concurrency['group'])
                self.assertIn('github.ref', concurrency['group'])

    def test_every_job_has_a_bounded_execution_time(self):
        for path, workflow in workflows():
            for name, job in workflow['jobs'].items():
                with self.subTest(workflow=path.name, job=name):
                    self.assertLessEqual(int(job['timeout-minutes']), 45)

    def test_large_package_caches_are_saved_only_on_master(self):
        for path, workflow in workflows():
            for job in workflow['jobs'].values():
                for step in job['steps']:
                    if step.get('name') == 'Cache NuGet downloads':
                        self.assertEqual('actions/cache/restore@v4', step['uses'])
                    if step.get('uses') == 'actions/cache/save@v4':
                        with self.subTest(workflow=path.name):
                            self.assertIn("github.ref == 'refs/heads/master'", step['if'])
                            self.assertIn("github.event_name == 'push'", step['if'])

    def test_artifact_retention_is_explicit_and_bounded(self):
        count = 0
        for path, workflow in workflows():
            for job in workflow['jobs'].values():
                for step in job['steps']:
                    if step.get('uses', '').startswith('actions/upload-artifact@'):
                        with self.subTest(workflow=path.name, step=step.get('name')):
                            days = int(step['with']['retention-days'])
                            self.assertGreater(days, 0)
                            self.assertLessEqual(days, 14)
                            count += 1
        self.assertGreater(count, 0)

    def test_main_acceptance_and_coverage_gate_remain_unconditional(self):
        workflow = dict((p.name, w) for p, w in workflows())['ci.yml']
        self.assertNotIn('paths', workflow['on']['pull_request'] or {})
        job = workflow['jobs']['build-test']
        self.assertNotIn('if', job)
        gates = [s for s in job['steps']
                 if 'scripts/verify-test-results.py' in s.get('run', '')]
        self.assertEqual(1, len(gates))
        self.assertNotIn('continue-on-error', gates[0])
        self.assertNotIn('if', gates[0])
        self.assertNotIn('continue-on-error', job)


if __name__ == '__main__':
    unittest.main()
