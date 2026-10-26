import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('conversion', Path(__file__).resolve().parents[1] / 'prepare-expanded-macro.py')
conversion = importlib.util.module_from_spec(spec); spec.loader.exec_module(conversion)


class MacroConversionTests(unittest.TestCase):
    def corpus(self, root, text):
        path = root / 'macro/UNRATE/2006-01-01.csv'; path.parent.mkdir(parents=True); path.write_text(text)
        record = dict(path='macro/UNRATE/2006-01-01.csv', sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                      status='Captured', observedAt='2026-10-26T10:00:00+00:00')
        (root / 'manifest.json').write_text(json.dumps([record]))
        return path

    def test_conversion_preserves_actual_capture_and_conservative_vintage_time(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory); self.corpus(root, 'observation_date,UNRATE_20060101\n2005-11-01,5.0\n')
            output = root / 'native.json'; conversion.convert([root], output); row = json.loads(output.read_text())[0]
            self.assertEqual(row['RecordedAtUtc'], '2026-10-26T10:00:00+00:00')
            self.assertEqual(row['AvailableAtUtc'], '2006-01-02T06:00:00+00:00')
            self.assertEqual(row['Value'], 5.0)

    def test_future_observation_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory); self.corpus(root, 'observation_date,UNRATE_20060101\n2007-01-01,5.0\n')
            with self.assertRaises(ValueError): conversion.convert([root], root / 'native.json')

    def test_changed_source_bytes_are_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory); path = self.corpus(root, 'observation_date,UNRATE_20060101\n2005-11-01,5.0\n')
            path.write_text(path.read_text() + '2005-12-01,6.0\n')
            with self.assertRaises(ValueError): conversion.convert([root], root / 'native.json')


if __name__ == '__main__': unittest.main()
