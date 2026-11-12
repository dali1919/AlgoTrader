"""Proof collection rejects ambiguous identities and preserves actual retained bytes."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
import http.client
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location('debt_calculations', Path(__file__).resolve().parents[1] / 'collect-debt-calculations.py')
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class DebtCalculationTests(unittest.TestCase):
    def index(self, names, cik='1234567', accession='000123456724000001'):
        return json.dumps({'directory': {'name': f'/Archives/edgar/data/{cik}/{accession}', 'item': [{'name': name} for name in names]}}).encode()

    def test_unique_exact_filing_selects_network_and_instance(self):
        raw = self.index(['issuer_cal.xml', 'issuer_htm.xml', 'issuer_pre.xml'])
        self.assertEqual(MODULE.calculation_name(raw, '1234567', '000123456724000001'), 'issuer_cal.xml')
        self.assertEqual(MODULE.instance_name(raw, 'issuer_cal.xml'), 'issuer_htm.xml')
        self.assertEqual(MODULE.instance_name(self.index(['issuer_cal.xml', 'issuer.xml']), 'issuer_cal.xml'), 'issuer.xml')

    def test_unique_schema_is_selected_only_without_a_standalone_calculation(self):
        raw = self.index(['issuer.xsd', 'issuer_htm.xml'])
        self.assertEqual(MODULE.calculation_name(raw, '1234567', '000123456724000001'), 'issuer.xsd')
        self.assertEqual(MODULE.instance_name(self.index(['issuer.xsd', 'issuer.xml', 'another.xml']), 'issuer.xsd'), 'issuer.xml')
        self.assertEqual(MODULE.calculation_name(self.index(['issuer.xsd', 'issuer_cal.xml']), '1234567', '000123456724000001'), 'issuer_cal.xml')
        for names in [['a.xsd', 'b.xsd'], ['../issuer.xsd'], ['%2fissuer.xsd']]:
            with self.subTest(names=names), self.assertRaises(ValueError):
                MODULE.calculation_name(self.index(names), '1234567', '000123456724000001')

    def test_embedded_schema_capture_retains_original_bytes_and_instance(self):
        index = self.index(['issuer.xsd', 'issuer_htm.xml'])
        schema = b'<schema xmlns="http://www.w3.org/2001/XMLSchema"><annotation><appinfo><link:linkbase xmlns:link="http://www.xbrl.org/2003/linkbase"><link:calculationLink/></link:linkbase></appinfo></annotation></schema>'
        class Client:
            def get(self, url):
                return (index if url.endswith('index.json') else schema if url.endswith('.xsd') else b'<raw/>'), '2026-11-02T00:00:00+00:00'
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary)
            row = MODULE.collect_capture(directory, '0001234567', '0001234567-24-000001', Client())
            self.assertEqual(row['status'], 'Captured')
            self.assertTrue(row['url'].endswith('issuer.xsd'))
            self.assertEqual((directory / row['path']).read_bytes(), schema)
            self.assertEqual(row['sha256'], MODULE.digest(schema))
            self.assertEqual(row['instanceStatus'], 'Captured')

    def test_schema_without_explicit_calculation_or_malformed_xml_stays_blocked(self):
        index = self.index(['issuer.xsd', 'issuer_htm.xml'])
        for schema in [b'<schema xmlns="http://www.w3.org/2001/XMLSchema"/>', b'<broken>',
                       b'<link:linkbase xmlns:link="http://www.xbrl.org/2003/linkbase"><link:calculationLink/></link:linkbase>']:
            class Client:
                def get(self, url):
                    return (index if url.endswith('index.json') else schema), '2026-11-02T00:00:00+00:00'
            with tempfile.TemporaryDirectory() as temporary, self.subTest(schema=schema):
                row = MODULE.collect_capture(Path(temporary), '0001234567', '0001234567-24-000001', Client())
                self.assertEqual(row['status'], 'Blocked')

    def test_ambiguous_or_escaping_filenames_and_wrong_issuer_are_rejected(self):
        for names in [[], ['a_cal.xml', 'b_cal.xml'], ['../a_cal.xml'], ['%2fa_cal.xml']]:
            with self.subTest(names=names), self.assertRaises(ValueError):
                MODULE.calculation_name(self.index(names), '1234567', '000123456724000001')
        with self.assertRaises(ValueError):
            MODULE.calculation_name(self.index(['issuer_cal.xml']), '1', '000123456724000001')
        with self.assertRaises(ValueError):
            MODULE.instance_name(self.index(['a_htm.xml', 'b_htm.xml']), 'issuer_cal.xml')

    def test_real_capture_binds_raw_bytes_hashes_urls_and_immutable_manifest(self):
        raw = self.index(['issuer_cal.xml', 'issuer_htm.xml'])
        class Client:
            def get(self, url):
                return (raw if url.endswith('index.json') else b'<raw/>'), '2026-11-02T00:00:00+00:00'
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary)
            capture = MODULE.collect_capture(directory, '0001234567', '0001234567-24-000001', Client())
            self.assertEqual(capture['status'], 'Captured')
            self.assertEqual(capture['instanceStatus'], 'Captured')
            self.assertEqual((directory / capture['instancePath']).read_bytes(), b'<raw/>')
            self.assertEqual(capture['instanceSha256'], MODULE.digest(b'<raw/>'))
            source = {'cik': '0001234567', 'sha256': 'company-hash'}
            first = MODULE.save_manifest(directory, source, {capture['accession']: capture})
            self.assertEqual(first['debtCalculationManifestSha256'], MODULE.digest(Path(first['debtCalculationManifestPath']).read_bytes()))
            before = Path(first['debtCalculationManifestPath']).read_bytes()
            MODULE.save_manifest(directory, source, {})
            self.assertEqual(Path(first['debtCalculationManifestPath']).read_bytes(), before)

    def test_unavailable_network_is_preserved_as_blocker(self):
        class Client:
            def get(self, url):
                raise OSError('source unavailable')
        with tempfile.TemporaryDirectory() as temporary:
            row = MODULE.collect_capture(Path(temporary), '0001234567', '0001234567-24-000001', Client())
            self.assertEqual(row['status'], 'Blocked')
            self.assertIn('source unavailable', row['reason'])
            self.assertNotIn('sha256', row)

    def test_company_facts_identity_and_bytes_are_verified_before_collection(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / 'facts.json'
            raw = json.dumps({'cik': 1234567, 'facts': {'us-gaap': {'Assets': {'units': {'USD': [
                {'accn': 'a', 'form': '10-Q'}, {'accn': 'b', 'form': '8-K'}, {'accn': 'c', 'form': '10-K', 'start': '2020-01-01'}]}}}}}).encode()
            path.write_bytes(raw)
            source = {'symbol': 'TEST', 'cik': '0001234567', 'path': str(path), 'sha256': MODULE.digest(raw)}
            self.assertEqual(MODULE.accessions_for(source), ['a'])
            with self.assertRaises(ValueError):
                MODULE.accessions_for({**source, 'cik': '0000000001'})
            path.write_bytes(raw + b' ')
            with self.assertRaises(ValueError):
                MODULE.accessions_for(source)

    def test_truncated_write_is_rejected_before_capture_is_accepted(self):
        original = Path.write_bytes
        def truncated(path, raw):
            return original(path, raw[:-1])
        with tempfile.TemporaryDirectory() as temporary, patch.object(Path, 'write_bytes', truncated):
            with self.assertRaises(OSError):
                MODULE.retain(Path(temporary), 'capture', b'original', '.xml')

    def test_truncated_http_response_is_retried_then_preserved_as_blocker(self):
        class Response:
            def __enter__(self):
                return self

            def __exit__(self, *args):
                return False

            def read(self, size):
                raise http.client.IncompleteRead(b'partial')
        with tempfile.TemporaryDirectory() as folder, patch.object(MODULE.urllib.request, 'urlopen', return_value=Response()) as request, patch.object(MODULE.time, 'sleep'):
            row = MODULE.collect_capture(Path(folder), '0001234567', '0001234567-24-000001', MODULE.CaptureClient())
            self.assertEqual(request.call_count, 2)
            self.assertEqual(row['status'], 'Blocked')
            self.assertIn('IncompleteRead', row['reason'])
            self.assertNotIn('sha256', row)

    def test_rate_limit_and_immutable_collision_are_enforced(self):
        with self.assertRaises(ValueError):
            MODULE.CaptureClient(9)
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary)
            name = MODULE.retain(directory, 'capture', b'original', '.xml')
            (directory / name).write_bytes(b'tampered')
            with self.assertRaises(ValueError):
                MODULE.retain(directory, 'capture', b'original', '.xml')

    def test_optional_inline_html_capture_is_bound_without_changing_default_requests(self):
        index = self.index(['issuer_cal.xml', 'issuer_htm.xml', 'issuer.htm'])
        class Client:
            inline_html = True
            def get(self, url):
                return (index if url.endswith('index.json') else b'<html/>' if url.endswith('.htm') else b'<raw/>'), '2026-11-12T00:00:00+00:00'
        with tempfile.TemporaryDirectory() as directory:
            row = MODULE.collect_capture(Path(directory), '0001234567', '0001234567-24-000001', Client())
            self.assertEqual(row.get('htmlStatus'), 'Captured')
            self.assertEqual((Path(directory) / row['htmlPath']).read_bytes(), b'<html/>')
            self.assertEqual(row['htmlSha256'], MODULE.digest(b'<html/>'))
            self.assertTrue(row['htmlUrl'].endswith('/issuer.htm'))
            self.assertEqual(row['instanceStatus'], 'Captured')

    def test_unavailable_inline_html_preserves_existing_calculation_evidence(self):
        index = self.index(['issuer_cal.xml', 'issuer_htm.xml', 'issuer.htm'])
        class Client:
            inline_html = True
            def get(self, url):
                if url.endswith('.htm'):
                    raise OSError('HTML unavailable')
                return (index if url.endswith('index.json') else b'<raw/>'), '2026-11-12T00:00:00+00:00'
        with tempfile.TemporaryDirectory() as directory:
            row = MODULE.collect_capture(Path(directory), '0001234567', '0001234567-24-000001', Client())
            self.assertEqual(row['status'], 'Captured')
            self.assertEqual(row.get('htmlStatus'), 'Blocked')
            self.assertNotIn('htmlSha256', row)

    def test_ambiguous_primary_html_is_not_guessed(self):
        index = self.index(['issuer_cal.xml', 'issuer_htm.xml', 'issuer.htm', 'issuer.html'])
        class Client:
            inline_html = True
            def get(self, url):
                return (index if url.endswith('index.json') else b'<raw/>'), '2026-11-12T00:00:00+00:00'
        with tempfile.TemporaryDirectory() as directory:
            row = MODULE.collect_capture(Path(directory), '0001234567', '0001234567-24-000001', Client())
            self.assertEqual(row.get('htmlStatus'), 'Blocked')

    def test_inline_resume_never_requests_an_origin_outside_the_exact_sec_filing(self):
        index = self.index(['issuer_cal.xml', 'issuer_htm.xml', 'issuer.htm'])
        class Client:
            def __init__(self):
                self.urls = []
            def get(self, url):
                self.urls.append(url)
                return (index if url.endswith('index.json') else b'<raw/>'), '2026-11-12T00:00:00+00:00'
        with tempfile.TemporaryDirectory() as directory:
            client = Client()
            row = MODULE.collect_capture(Path(directory), '0001234567', '0001234567-24-000001', client)
            row['indexUrl'] = 'https://example.com/index.json'
            MODULE.capture_inline(Path(directory), row, client)
            self.assertEqual(row['htmlStatus'], 'Blocked')
            self.assertTrue(all(url.startswith('https://www.sec.gov/Archives/edgar/data/1234567/') for url in client.urls))


if __name__ == '__main__':
    unittest.main()


