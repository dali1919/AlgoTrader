import datetime as dt
import importlib.util
import json
from pathlib import Path
import unittest


spec = importlib.util.spec_from_file_location('supplements', Path(__file__).resolve().parents[1] / 'collect-sec-filing-supplements.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class FilingSupplementTests(unittest.TestCase):
    def metadata(self):
        return {'cik': '1234567', 'filings': {'recent': {
            'accessionNumber': ['new-quarter', 'late-old-amendment', 'future'],
            'filingDate': ['2026-08-01', '2026-09-01', '2026-11-01'],
            'reportDate': ['2026-06-30', '2024-12-31', '2026-09-30'],
            'form': ['10-Q', '10-K/A', '10-Q'], 'primaryDocument': ['q.htm', 'a.htm', 'f.htm']}}}

    def test_latest_period_excludes_future_filing_and_late_older_amendment(self):
        row = module.latest_filing(json.dumps(self.metadata()).encode(), '0001234567', dt.date(2026, 10, 28))
        self.assertEqual(row['accessionNumber'], 'new-quarter')

    def test_wrong_issuer_is_rejected(self):
        with self.assertRaises(ValueError):
            module.latest_filing(json.dumps(self.metadata()).encode(), '0007654321', dt.date(2026, 10, 28))

    def test_metadata_array_mismatch_is_rejected(self):
        value = self.metadata()
        value['filings']['recent']['reportDate'].pop()
        with self.assertRaises(ValueError):
            module.latest_filing(json.dumps(value).encode(), '0001234567', dt.date(2026, 10, 28))

    def test_absent_eligible_filing_is_not_fabricated(self):
        with self.assertRaises(ValueError):
            module.latest_filing(json.dumps(self.metadata()).encode(), '0001234567', dt.date(2020, 1, 1))


if __name__ == '__main__':
    unittest.main()
