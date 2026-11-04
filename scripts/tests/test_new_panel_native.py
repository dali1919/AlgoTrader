import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
DOTNET = os.environ.get('DOTNET_HOST_PATH', 'dotnet')
PROJECT = ROOT / 'research/new-panel-pilot/native/NativePanelReplay.csproj'


class NewPanelNativeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run([DOTNET, 'build', str(PROJECT), '-c', 'Release', '--nologo'], check=True)
        cls.assembly = PROJECT.parent / 'bin/Release/net8.0/NativePanelReplay.dll'

    def replay(self, decision='2024-03-01T21:00:00+00:00', mutate=False):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            tags = {}
            for tag, values in [('Revenues', [100, 110]), ('NetIncomeLoss', [10, 22]),
                                ('NetCashProvidedByUsedInOperatingActivities', [20, 27.5]),
                                ('Assets', [100, 120])]:
                rows = []
                for year, value in zip([2022, 2023], values):
                    row = {'end': f'{year}-12-31', 'filed': f'{year+1}-02-01',
                           'accn': str(year), 'form': '10-K', 'val': value}
                    if tag != 'Assets':
                        row['start'] = f'{year}-01-01'
                    rows.append(row)
                tags[tag] = {'units': {'USD': rows}}
            source = root / 'facts.json'
            source.write_text(json.dumps({'cik': 1, 'facts': {'us-gaap': tags}}))
            request = [{'Symbol': 'TEST', 'Cik': '0000000001', 'DecisionAt': decision,
                        'SourcePath': str(source), 'SourceHash': hashlib.sha256(source.read_bytes()).hexdigest(),
                        'MaximumAgeDays': 180}]
            if mutate:
                source.write_text(source.read_text() + ' ')
            (root / 'request.json').write_text(json.dumps(request))
            result = subprocess.run([DOTNET, str(self.assembly), str(root / 'request.json'), str(root / 'out.json')],
                                    capture_output=True, text=True)
            return result, json.loads((root / 'out.json').read_text()) if result.returncode == 0 else None

    def test_same_source_with_different_debt_evidence_does_not_reuse_unqualified_cache(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            accession = '0000000001-24-000001'
            amounts = {'Assets': 2000, 'AssetsCurrent': 800, 'AssetsNoncurrent': 1200,
                       'LiabilitiesAndStockholdersEquity': 2000, 'LiabilitiesCurrent': 500,
                       'ShortTermBorrowings': 100, 'OtherLiabilitiesCurrent': 400,
                       'LongTermDebtNoncurrent': 900, 'StockholdersEquity': 600, 'Revenues': 100}
            tags = {}
            for name, value in amounts.items():
                fact = {'end': '2023-12-31', 'filed': '2024-02-01', 'accn': accession, 'form': '10-K', 'val': value}
                if name == 'Revenues':
                    fact['start'] = '2023-01-01'
                tags[name] = {'units': {'USD': [fact]}}
            source = root / 'facts.json'
            source.write_text(json.dumps({'cik': 1, 'facts': {'us-gaap': tags}}))
            edges = [('Assets', 'AssetsCurrent'), ('Assets', 'AssetsNoncurrent'),
                     ('LiabilitiesAndStockholdersEquity', 'LiabilitiesCurrent'),
                     ('LiabilitiesAndStockholdersEquity', 'LongTermDebtNoncurrent'),
                     ('LiabilitiesAndStockholdersEquity', 'StockholdersEquity'),
                     ('LiabilitiesCurrent', 'ShortTermBorrowings'), ('LiabilitiesCurrent', 'OtherLiabilitiesCurrent')]
            locations = ''.join(f"<l:loc x:label='{name}' x:href='taxonomy.xsd#us-gaap_{name}'/>" for name in amounts)
            arcs = ''.join(f"<l:calculationArc x:arcrole='http://www.xbrl.org/2003/arcrole/summation-item' x:from='{a}' x:to='{b}' weight='1'/>" for a, b in edges)
            xml = f"<l:linkbase xmlns:l='http://www.xbrl.org/2003/linkbase' xmlns:x='http://www.w3.org/1999/xlink'><l:calculationLink x:role='https://example.org/BalanceSheet'>{locations}{arcs}</l:calculationLink></l:linkbase>"
            calculation = root / 'issuer_cal.xml'
            calculation.write_text(xml)
            manifest = root / 'manifest.json'
            manifest.write_text(json.dumps({'cik': '0000000001', 'companyFactsSha256': hashlib.sha256(source.read_bytes()).hexdigest(),
                'captures': [{'accession': accession, 'status': 'Captured', 'path': calculation.name,
                    'sha256': hashlib.sha256(calculation.read_bytes()).hexdigest(), 'observedAt': '2026-11-02T00:00:00Z',
                    'url': 'https://www.sec.gov/Archives/edgar/data/1/000000000124000001/issuer_cal.xml'}]}))
            request = {'Symbol': 'SYNTHETIC', 'Cik': '0000000001', 'DecisionAt': '2024-03-01T21:00:00Z',
                       'SourcePath': str(source), 'SourceHash': hashlib.sha256(source.read_bytes()).hexdigest(), 'MaximumAgeDays': 180}
            qualified = {**request, 'DecisionAt': '2024-03-02T21:00:00Z', 'DebtCalculationManifestPath': str(manifest),
                         'DebtCalculationManifestSha256': hashlib.sha256(manifest.read_bytes()).hexdigest()}
            (root / 'requests.json').write_text(json.dumps([request, qualified]))
            result = subprocess.run([DOTNET, str(self.assembly), str(root / 'requests.json'), str(root / 'out.json')], capture_output=True, text=True)
            self.assertEqual(result.returncode, 0, result.stderr)
            snapshots = json.loads((root / 'out.json').read_text())
            self.assertIsNone(snapshots[0]['Values'][3])
            self.assertEqual(snapshots[1]['Values'][3], .5)

    def test_actual_native_builder_reproduces_four_coherent_ratios(self):
        result, output = self.replay()
        self.assertEqual(result.returncode, 0, result.stderr)
        snapshot = output[0]
        values = dict(zip(snapshot['FeatureNames'], snapshot['Values']))
        for name, expected in [('RevenueYoY', .1), ('NetMargin', .2), ('CfoToAssets', .25), ('Accruals', -.05)]:
            self.assertAlmostEqual(values[name], expected)
        self.assertTrue(all(row['AvailableFrom'] < snapshot['DecisionAt'] for row in snapshot['Dependencies']))

    def test_source_hash_mismatch_fails_before_output(self):
        result, output = self.replay(mutate=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIsNone(output)
        self.assertIn('Source hash mismatch', result.stderr)

    def test_publication_midnight_is_strict(self):
        result, output = self.replay('2024-02-02T05:00:00+00:00')
        self.assertEqual(result.returncode, 0, result.stderr)
        values = dict(zip(output[0]['FeatureNames'], output[0]['Values']))
        self.assertIsNone(values['RevenueYoY'])
        result, output = self.replay('2024-02-02T05:00:01+00:00')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertAlmostEqual(dict(zip(output[0]['FeatureNames'], output[0]['Values']))['RevenueYoY'], .1)

    def test_stale_features_remain_missing(self):
        result, output = self.replay('2024-08-01T20:00:00+00:00')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue(all(v is None for v in output[0]['Values']))


if __name__ == '__main__':
    unittest.main()
