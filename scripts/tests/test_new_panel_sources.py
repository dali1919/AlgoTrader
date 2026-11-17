import datetime as dt
import importlib.util
import hashlib
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('sources', Path(__file__).resolve().parents[1] / 'qualify-new-panel-sources.py')
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)

source_spec = importlib.util.spec_from_file_location('frozen_native_sources', Path(__file__).resolve().parents[1] / 'verify-frozen-native-sources.py')
source_verifier = importlib.util.module_from_spec(source_spec)
source_spec.loader.exec_module(source_verifier)


def fact(value, filed='2024-02-01', accession='a', start='2023-01-01', end='2023-12-31'):
    row = {'val': value, 'filed': filed, 'accn': accession, 'end': end, 'form': '10-K'}
    if start:
        row['start'] = start
    return row


def document(tags):
    return {'cik': 1, 'facts': {'us-gaap': {k: {'units': {'USD': v}} for k, v in tags.items()}}}


class NewPanelSourceTests(unittest.TestCase):
    def index(self, tags):
        return audit.SourceIndex(document(tags), '0000000001', 'a' * 64, '2026-10-27T11:19:00+00:00')

    def test_future_restatement_does_not_replace_known_value(self):
        index = self.index({'Revenues': [fact(100), fact(200, '2025-02-01', 'b')]})
        values = index.at('2024-03-01T21:00:00+00:00')
        self.assertEqual(values['Revenue', '2023-01-01', '2023-12-31']['value'], 100)

    def test_alias_priority_precedes_value_and_input_order(self):
        index = self.index({'Revenues': [fact(999)], 'SalesRevenueNet': [fact(100)]})
        self.assertEqual(index.at('2024-03-01T21:00:00+00:00')['Revenue', '2023-01-01', '2023-12-31']['value'], 100)

    def test_publication_boundary_uses_strict_new_york_midnight(self):
        index = self.index({'Revenues': [fact(100)]})
        self.assertEqual(index.at('2024-02-02T05:00:00+00:00'), {})
        self.assertTrue(index.at('2024-02-02T05:00:01+00:00'))

    def test_conflicting_same_accession_values_are_rejected(self):
        with self.assertRaises(ValueError):
            self.index({'Revenues': [fact(100), fact(101)]})

    def test_cash_components_require_same_accession_and_signed_sum(self):
        tags = {'NetCashProvidedByUsedInOperatingActivitiesContinuingOperations': [fact(100)],
                'CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations': [fact(-10)]}
        index = self.index(tags)
        self.assertEqual(index.at('2024-03-01T21:00:00+00:00')['OperatingCashFlow', '2023-01-01', '2023-12-31']['value'], 90)
        tags['CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations'] = [fact(-10, accession='b')]
        self.assertNotIn(('OperatingCashFlow', '2023-01-01', '2023-12-31'), self.index(tags).at('2024-03-01T21:00:00+00:00'))

    def test_cumulative_difference_retains_both_source_references(self):
        index = self.index({'Revenues': [fact(100, end='2023-03-31'), fact(250, end='2023-06-30')]})
        row = index.at('2024-03-01T21:00:00+00:00')['Revenue', '2023-04-01', '2023-06-30']
        self.assertEqual(row['value'], 150)
        self.assertEqual(len(row['references']), 2)

    def test_four_ratios_use_exact_current_and_prior_assets(self):
        tags = {tag: [fact(a, end='2022-12-31', start=None if tag == 'Assets' else '2022-01-01'),
                      fact(b, start=None if tag == 'Assets' else '2023-01-01')]
                for tag, a, b in [('Revenues', 100, 110), ('NetIncomeLoss', 10, 22),
                                  ('NetCashProvidedByUsedInOperatingActivities', 20, 27.5), ('Assets', 100, 120)]}
        values, refs = self.index(tags).ratios('2024-03-01T21:00:00+00:00', 180)
        for a, b in zip(values, [.1, .2, .25, -.05]):
            self.assertAlmostEqual(a, b)
        self.assertTrue(refs)

    def test_missing_quarter_does_not_create_complete_ttm(self):
        self.assertIsNone(audit.flow_value({('Revenue', '2023-10-01', '2023-12-31'): {'value': 1}}, 'Revenue', '2023-12-31'))

    def test_every_split_is_an_action_even_if_ratio_is_conventional(self):
        events = {'splits': {'x': {'date': 100, 'numerator': 3, 'denominator': 1}}}
        self.assertEqual(audit.action_indices(events, {100: 7}), {7})

    def test_future_action_invalidates_date_instead_of_dropping_member(self):
        self.assertFalse(audit.month_outcomes_pass([{'futureReview': False}, {'futureReview': True}], True))
        self.assertFalse(audit.month_outcomes_pass([{'futureReview': False}], False))

    def test_action_window_boundaries_are_closed_at_decision_and_exit(self):
        self.assertTrue(audit.has_action({10}, 10, 20))
        self.assertTrue(audit.has_action({20}, 10, 20))
        self.assertFalse(audit.has_action({9, 21}, 10, 20))

    def test_entry_ex_date_dividend_is_not_received(self):
        self.assertAlmostEqual(audit.cash_return([100, 90, 99], [100, 90, 99], [0, 10, 0], 1, 2), .1)

    def test_nonfinite_adjusted_close_cannot_bypass_factor_audit(self):
        with self.assertRaises(ValueError):
            audit.factor_anomalies([100, 101], [100, float('nan')], [0, 0])

    def test_factor_jump_without_cash_is_quarantined(self):
        self.assertEqual(audit.factor_anomalies([100, 100], [90, 100], [0, 0]), {1})

    def test_source_identity_mismatch_is_rejected(self):
        with self.assertRaises(ValueError):
            audit.SourceIndex(document({}), '0000000002', 'a' * 64, '2026-10-27T11:19:00+00:00')

    def test_changed_native_dependency_value_is_rejected(self):
        index = self.index({'Revenues': [fact(100)]})
        dependency = {'Issuer': '0000000001', 'Concept': 'Revenue', 'Unit': 'USD',
                      'PeriodStart': '2023-01-01', 'PeriodEnd': '2023-12-31', 'Version': 'a',
                      'Value': 101, 'AvailableFrom': '2024-02-02T05:00:00+00:00',
                      'FirstObservedAt': '2026-10-27T11:19:00+00:00', 'SourceHash': 'a' * 64}
        with self.assertRaisesRegex(ValueError, 'Dependency value'):
            index.check_dependency(dependency, '2024-03-01T21:00:00+00:00')

    def test_signed_cash_components_do_not_override_explicit_total(self):
        index = self.index({'NetCashProvidedByUsedInOperatingActivities': [fact(77)],
                            'NetCashProvidedByUsedInOperatingActivitiesContinuingOperations': [fact(100)],
                            'CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations': [fact(-10)]})
        self.assertEqual(index.at('2024-03-01T21:00:00+00:00')['OperatingCashFlow', '2023-01-01', '2023-12-31']['value'], 77)

    def test_inherited_membership_tampering_is_rejected(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'monthly.csv'
            original = b'date,names\n2024-01-31,15\n'
            path.write_bytes(original)
            expected = hashlib.sha256(original).hexdigest()
            audit.require_hash(path, expected)
            path.write_bytes(b'date,names\n2024-01-31,19\n')
            with self.assertRaises(ValueError):
                audit.require_hash(path, expected)

    def test_csv_binding_accepts_only_line_ending_conversion(self):
        with tempfile.TemporaryDirectory() as folder:
            a, b = Path(folder) / 'retained.csv', Path(folder) / 'committed.csv'
            a.write_bytes(b'date,names\r\n2024-01-31,15\r\n')
            b.write_bytes(b'date,names\n2024-01-31,15\n')
            audit.require_same_text(a, b)
            a.write_bytes(b'date,names\r\n2024-01-31,19\r\n')
            with self.assertRaises(ValueError):
                audit.require_same_text(a, b)

    def test_frozen_receipt_matches_committed_protocol_and_auditor(self):
        root = Path(__file__).resolve().parents[2]
        scope = root / 'research/new-panel-pilot/source-qualification'
        receipt = json.loads((scope / 'results/freeze-receipt.json').read_text())
        self.assertEqual(receipt['qualificationProtocolSha256'], hashlib.sha256((scope / 'protocol.v1.json').read_bytes()).hexdigest())
        self.assertEqual(receipt['auditSha256'], hashlib.sha256((root / 'scripts/qualify-new-panel-sources.py').read_bytes()).hexdigest())
        for name in ['monthly-qualification.csv', 'qualified-history.csv', 'summary.json']:
            self.assertEqual(receipt['outputHashes'][name], hashlib.sha256((scope / 'results' / name).read_bytes()).hexdigest())

    def test_native_producer_binding_matches_actual_repository_sources(self):
        root = Path(__file__).resolve().parents[2]
        scope = root / 'research/new-panel-pilot/source-qualification/results'
        binding = json.loads((scope / 'native-producer-binding.json').read_text())
        migrations = json.loads((scope.parent / 'source-migrations.json').read_text())
        self.assertTrue(source_verifier.verify(root, binding, migrations))

    def test_current_migration_dependency_tampering_is_rejected(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            (root / 'current.cs').write_bytes(b'current')
            (root / 'archived.cs').write_bytes(b'frozen')
            (root / 'profiles.cs').write_bytes(b'profiles')
            frozen = hashlib.sha256(b'frozen').hexdigest()
            binding = {'nativeSources': {'current.cs': frozen}}
            migrations = {'current.cs': {'frozenSourceSha256': frozen,
                'currentSourceSha256': hashlib.sha256(b'current').hexdigest(), 'archivedSourcePath': 'archived.cs',
                'reason': 'Explicit current dependency; historical source unchanged',
                'currentSourceDependencies': {'profiles.cs': hashlib.sha256(b'profiles').hexdigest()}}}
            self.assertTrue(source_verifier.verify(root, binding, migrations))
            (root / 'profiles.cs').write_bytes(b'changed')
            with self.assertRaises(ValueError):
                source_verifier.verify(root, binding, migrations)


if __name__ == '__main__':
    unittest.main()
