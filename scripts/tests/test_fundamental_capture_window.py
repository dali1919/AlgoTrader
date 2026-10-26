import importlib.util
import hashlib
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('sources', Path(__file__).resolve().parents[1] / 'collect-fundamental-research.py')
sources = importlib.util.module_from_spec(spec); spec.loader.exec_module(sources)


class MacroCaptureWindowTests(unittest.TestCase):
    def test_explicit_early_observations_are_in_every_vintage_url(self):
        jobs = sources.capture_jobs(2006, 2006, '2004-01-01', False)
        self.assertEqual(len(jobs), 36)
        self.assertTrue(all('cosd=2004-01-01' in url for _, url in jobs))
        self.assertTrue(jobs[0][0].endswith('2006-01-01.csv'))

    def test_old_capture_window_cannot_be_reused_for_a_new_request(self):
        with self.assertRaises(ValueError):
            sources.validate_capture({'sha256': hashlib.sha256(b'bytes').hexdigest(), 'url': 'old-window'}, b'bytes', 'new-window')

    def test_legacy_defaults_keep_existing_capture_urls(self):
        jobs = sources.capture_jobs(2015, 2015)
        self.assertEqual(len(jobs), 38)
        self.assertIn('cosd=2008-01-01', jobs[0][1])

    def test_observation_window_cannot_start_after_vintage(self):
        with self.assertRaises(ValueError): sources.capture_jobs(2006, 2006, '2008-01-01')


if __name__ == '__main__': unittest.main()
