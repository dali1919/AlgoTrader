import importlib.util
from pathlib import Path
import unittest
import json
import tempfile


spec = importlib.util.spec_from_file_location('filing_facts', Path(__file__).resolve().parents[1] / 'sec-filing-facts.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


def instance(value='100', extra='', scheme='http://www.xbrl.org/2003/iso4217', entity='1234567', dimension=''):
    return f'''<x:xbrl xmlns:x="http://www.xbrl.org/2003/instance" xmlns:g="http://fasb.org/us-gaap/2026" xmlns:iso="{scheme}">
      <x:context id="c"><x:entity><x:identifier scheme="http://www.sec.gov/CIK">{entity}</x:identifier>{dimension}</x:entity><x:period><x:startDate>2026-01-01</x:startDate><x:endDate>2026-06-30</x:endDate></x:period></x:context>
      <x:unit id="usd"><x:measure>iso:USD</x:measure></x:unit>
      <g:Revenues contextRef="c" unitRef="usd" decimals="INF">{value}</g:Revenues>{extra}</x:xbrl>'''.encode()


class FilingFactsTests(unittest.TestCase):
    def test_rebinding_preserves_parent_manifest_and_produces_usable_source_identity(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            original = root / 'original'
            original.mkdir()
            captures = root / 'captures'
            captures.mkdir()
            target = root / 'output'
            target.mkdir()
            parent = {'cik': '0001234567', 'companyFactsSha256': 'old', 'captures': []}
            manifest = original / 'manifest.json'
            raw = json.dumps(parent).encode()
            manifest.write_bytes(raw)
            (captures / 'instance.xml').write_bytes(instance())
            (captures / 'cal.xml').write_bytes(b'<calculation/>')
            source = {'symbol': 'TEST', 'cik': '0001234567', 'sha256': 'old',
                      'debtCalculationManifestPath': str(manifest), 'debtCalculationManifestSha256': module.digest(raw)}
            item = {'directory': str(captures), 'capture': {'accession': '0001234567-26-000001', 'status': 'Captured',
                    'path': 'cal.xml', 'sha256': module.digest(b'<calculation/>'),
                    'instancePath': 'instance.xml', 'instanceSha256': module.digest(instance())}}
            path, sha = module.bind_calculations(source, item, 'new', target)
            rebound = json.loads(Path(path).read_text())
            self.assertEqual(rebound['companyFactsSha256'], 'new')
            self.assertEqual(module.digest(Path(path).read_bytes()), sha)
            self.assertEqual(manifest.read_bytes(), raw)
            self.assertEqual((Path(path).parent / 'instance.xml').read_bytes(), instance())

    def test_wrong_filing_url_cannot_bind_instance(self):
        with self.assertRaises(ValueError):
            module.validate_reference('0001234567', '0001234567-26-000001',
                                      'https://www.sec.gov/Archives/edgar/data/1234567/000123456726000001/../other.xml',
                                      'https://data.sec.gov/submissions/CIK0001234567.json')

    def test_metadata_from_another_issuer_cannot_bind_publication_date(self):
        with self.assertRaises(ValueError):
            module.validate_reference('0001234567', '0001234567-26-000001',
                                      'https://www.sec.gov/Archives/edgar/data/1234567/000123456726000001/issuer.xml',
                                      'https://data.sec.gov/submissions/CIK0007654321.json')

    def test_exact_source_fact_preserves_value_and_duration(self):
        rows = module.extract(instance(), '0001234567')
        self.assertEqual(rows[0]['val'], 100)
        self.assertEqual(rows[0]['start'], '2026-01-01')

    def test_wrong_issuer_is_not_a_consolidated_fact(self):
        with self.assertRaises(ValueError):
            module.extract(instance(entity='7654321'), '0001234567')

    def test_dimensional_fact_is_not_flattened(self):
        with self.assertRaises(ValueError):
            module.extract(instance(dimension='<x:segment>subsidiary</x:segment>'), '0001234567')

    def test_lookalike_currency_namespace_is_rejected(self):
        with self.assertRaises(ValueError):
            module.extract(instance(scheme='https://example.org/currency'), '0001234567')

    def test_conflicting_duplicate_values_are_rejected(self):
        extra = '<g:Revenues contextRef="c" unitRef="usd" decimals="INF">101</g:Revenues>'
        with self.assertRaises(ValueError):
            module.extract(instance(extra=extra), '0001234567')

    def test_duplicate_unit_identifier_is_rejected(self):
        with self.assertRaises(ValueError):
            module.extract(instance(extra='<x:unit id="usd"><x:measure>iso:EUR</x:measure></x:unit>'), '0001234567')

    def test_currency_prefix_shadowing_is_rejected(self):
        with self.assertRaises(ValueError):
            module.extract(instance(extra='<x:unit xmlns:iso="https://example.org" id="other"><x:measure>iso:USD</x:measure></x:unit>'), '0001234567')

    def test_consistent_rounded_duplicate_uses_more_accurate_amount(self):
        extra = '<g:Revenues contextRef="c" unitRef="usd" decimals="-2">100</g:Revenues>'
        self.assertEqual(module.extract(instance(value='99', extra=extra), '0001234567')[0]['val'], 99)

    def test_projection_requires_exact_metadata_accession(self):
        metadata = {'cik': '1234567', 'filings': {'recent': {'accessionNumber': [], 'form': []}}}
        with self.assertRaises(ValueError):
            module.augment({'cik': 1234567, 'facts': {'us-gaap': {}}}, instance(), metadata, '0001234567', 'missing')

    def test_conflicting_existing_api_fact_is_not_overwritten(self):
        accession = '0001234567-26-000001'
        metadata = {'cik': '1234567', 'filings': {'recent': {'accessionNumber': [accession], 'form': ['10-Q'], 'filingDate': ['2026-08-01']}}}
        original = {'cik': 1234567, 'facts': {'us-gaap': {'Revenues': {'units': {'USD': [{'val': 101, 'start': '2026-01-01', 'end': '2026-06-30', 'accn': accession}]}}}}}
        with self.assertRaises(ValueError):
            module.augment(original, instance(), metadata, '0001234567', accession)

    def test_new_fact_uses_actual_filing_date(self):
        accession = '0001234567-26-000001'
        metadata = {'cik': '1234567', 'filings': {'recent': {'accessionNumber': [accession], 'form': ['10-Q'], 'filingDate': ['2026-08-01']}}}
        original = {'cik': 1234567, 'facts': {'us-gaap': {}}}
        projected, _ = module.augment(original, instance(), metadata, '0001234567', accession)
        self.assertEqual(projected['facts']['us-gaap']['Revenues']['units']['USD'][0]['filed'], '2026-08-01')
        self.assertEqual(original['facts']['us-gaap'], {})


if __name__ == '__main__':
    unittest.main()
