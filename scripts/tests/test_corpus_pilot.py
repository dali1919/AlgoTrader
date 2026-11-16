import importlib.util
import json
from pathlib import Path
import tempfile
import threading
import time
import unittest
from unittest.mock import patch


SCRIPT = Path(__file__).resolve().parents[1] / 'collect-corpus-pilot.py'
spec = importlib.util.spec_from_file_location('corpus_pilot', SCRIPT)
pilot = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pilot)


def roster():
    return [{'symbol': 'S' + str(i), 'cik': str(i + 1).zfill(10),
             'origin': 'retained62' if i < 62 else 'lifecycle-stress' if i < 82 else 'new-active'}
            for i in range(100)]


def facts(rows):
    return {'cik': 1, 'facts': {'us-gaap': {'Assets': {'units': {'USD': rows}}}}}


def asset(date, accession, form='10-Q'):
    return {'filed': date, 'end': date, 'form': form, 'accn': accession, 'val': 1}


class CorpusPilotTests(unittest.TestCase):
    def test_CaptureSources_BoundedConcurrentCaptureAndResume_PreservesBytes(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            calendar = root / 'sessions.json'
            calendar.write_text('[{"session":"2026-10-28","close":"2026-10-28T20:00:00+00:00"}]')
            protocol = root / 'protocol.json'
            protocol.write_text(json.dumps({'roster': roster(), 'calendar': {'path': 'sessions.json',
                'sha256': pilot.digest(calendar.read_bytes())}, 'throughSession': '2026-10-28',
                'filingSampleBudgetPerIssuer': 3}))
            protocol.with_suffix('.receipt.json').write_text(json.dumps({'protocolSha256': pilot.digest(protocol.read_bytes())}))
            state = {'calls': 0, 'active': 0, 'maximum': 0}
            lock = threading.Lock()

            class Client:
                def __init__(self, **kwargs):
                    pass

                def get(self, url):
                    with lock:
                        state['calls'] += 1
                        state['active'] += 1
                        state['maximum'] = max(state['maximum'], state['active'])
                    try:
                        time.sleep(.005)
                        cik = int(url.split('CIK')[1].split('.')[0])
                        document = {'cik': cik, 'facts': {}} if 'companyfacts' in url else {'cik': str(cik), 'filings': {}}
                        return json.dumps(document).encode(), '2026-11-16T12:00:00+00:00'
                    finally:
                        with lock:
                            state['active'] -= 1

            with patch.object(pilot.collector, 'CaptureClient', Client), patch('builtins.print'):
                pilot.capture_sources(protocol, root / 'capture')
                before = (root / 'capture/source-receipts.json').read_bytes()
                pilot.capture_sources(protocol, root / 'capture')
            self.assertEqual(state['calls'], 200)
            self.assertGreaterEqual(state['maximum'], 2)
            self.assertLessEqual(state['maximum'], 4)
            self.assertEqual(before, (root / 'capture/source-receipts.json').read_bytes())
            self.assertEqual(len(json.loads((root / 'capture/issuer-statuses.json').read_text())), 100)

    def test_ValidateRoster_CompleteFrozenSample_Accepts(self):
        pilot.validate_roster(roster())

    def test_ValidateRoster_MissingIssuer_Rejects(self):
        with self.assertRaises(ValueError):
            pilot.validate_roster(roster()[:-1])

    def test_ValidateRoster_DuplicateIdentity_Rejects(self):
        rows = roster()
        rows[-1]['cik'] = rows[0]['cik']
        with self.assertRaises(ValueError):
            pilot.validate_roster(rows)

    def test_ValidateRoster_TraversalSymbol_Rejects(self):
        rows = roster()
        rows[-1]['symbol'] = '../escape'
        with self.assertRaises(ValueError):
            pilot.validate_roster(rows)

    def test_ValidateRoster_InsufficientLifecycleCases_Rejects(self):
        rows = roster()
        rows[62]['origin'] = 'new-active'
        with self.assertRaises(ValueError):
            pilot.validate_roster(rows)

    def test_ValidateIssuer_MismatchedCompanyFacts_Rejects(self):
        with self.assertRaises(ValueError):
            pilot.validate_issuer({'cik': 2, 'facts': {}}, '0000000001', 'companyfacts')

    def test_ValidateIssuer_NonAsciiCik_Rejects(self):
        with self.assertRaises(ValueError):
            pilot.validate_issuer({'cik': '０００００００００１', 'facts': {}}, '0000000001', 'companyfacts')

    def test_SelectAccessions_FutureFilingExcludedAndDeterministicBudget_Accepts(self):
        rows = [asset(str(2010+i)+'-02-01', f'0000000001-{10+i:02d}-000001') for i in range(18)]
        result = pilot.select_accessions(facts(rows + rows[:2]), '2026-10-28', 3)
        self.assertEqual(result, ['0000000001-10-000001', '0000000001-18-000001', '0000000001-26-000001'])

    def test_SelectAccessions_ConflictingAccessionPublication_Rejects(self):
        rows = [asset('2020-02-01', '0000000001-20-000001'), asset('2020-02-02', '0000000001-20-000001')]
        with self.assertRaises(ValueError):
            pilot.select_accessions(facts(rows), '2026-10-28', 3)

    def test_SelectAccessions_InvalidChronology_Rejects(self):
        row = asset('2020-02-01', '0000000001-20-000001')
        row['end'] = '2020-03-01'
        with self.assertRaises(ValueError):
            pilot.select_accessions(facts([row]), '2026-10-28', 3)

    def test_SelectAccessions_NoAssets_ReturnsEmptyWithoutImputation(self):
        self.assertEqual(pilot.select_accessions({'facts': {}}, '2026-10-28', 3), [])

    def test_VerifyReceipt_ModifiedRawBytes_Rejects(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'facts.json'
            path.write_text('{}')
            receipt = {'path': str(path), 'sha256': pilot.digest(path.read_bytes())}
            path.write_text('{"changed":true}')
            with self.assertRaises(ValueError):
                pilot.verify_receipt(receipt)

    def test_ReconcileStatuses_BlockedIssuerStillCounted_Accepts(self):
        rows = roster()
        statuses = [{'symbol': r['symbol'], 'status': 'Blocked'} for r in rows]
        self.assertEqual(len(pilot.reconcile_statuses(rows, statuses)), 100)

    def test_ReconcileStatuses_SilentOmission_Rejects(self):
        with self.assertRaises(ValueError):
            pilot.reconcile_statuses(roster(), [])

    def test_ReconcileStatuses_DuplicateIssuer_Rejects(self):
        statuses = [{'symbol': r['symbol'], 'status': 'Blocked'} for r in roster()]
        with self.assertRaises(ValueError):
            pilot.reconcile_statuses(roster(), statuses + statuses[:1])


if __name__ == '__main__':
    unittest.main()
