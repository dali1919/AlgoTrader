import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location(
    'inventory', Path(__file__).resolve().parents[1] / 'expansion_inventory.py')
inventory = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(inventory)


class InventoryTests(unittest.TestCase):
    def row(self, first, end, complete=True):
        return {
            'symbol': 'A', 'firstIndex': first, 'endExclusive': end,
            'complete': complete,
            'valuesAtStart': [1] * 9 if complete else [1, 1, 1, None, 1, 1, 1, 1, 1],
            'debtQualificationSha256': 'a' * 64 if complete else None,
            'debtQualificationPolicy': 'SEC-BalanceSheet-DisjointDebt-v2',
        }

    def test_adjacent_complete_intervals_form_one_continuous_run(self):
        result = inventory.measure([self.row(0, 2), self.row(2, 4), self.row(4, 6, False)], 6)
        self.assertEqual((result['completeSessions'], result['longestCompleteRun'],
                          result['debtOnlyMissingSessions']), (4, 4, 2))

    def test_gap_and_overlap_cannot_inflate_history(self):
        for rows in [[self.row(0, 2), self.row(3, 6)], [self.row(0, 4), self.row(3, 6)]]:
            with self.assertRaises(ValueError):
                inventory.measure(rows, 6)

    def test_missing_proof_cannot_create_qualified_rows(self):
        row = self.row(0, 6)
        row['debtQualificationSha256'] = None
        with self.assertRaises(ValueError):
            inventory.measure([row], 6)

    def test_other_missing_feature_is_not_a_debt_only_opportunity(self):
        row = self.row(0, 6, False)
        row['valuesAtStart'][0] = None
        self.assertEqual(inventory.measure([row], 6)['debtOnlyMissingSessions'], 0)

    def test_repeated_values_are_one_fundamental_state(self):
        result = inventory.measure([self.row(0, 2), self.row(2, 6)], 6)
        self.assertEqual(result['distinctCompleteStates'], 1)

    def test_empty_support_fails_closed(self):
        with self.assertRaises(ValueError):
            inventory.measure([], 6)

    def test_nonfinite_or_boolean_feature_cannot_inflate_history(self):
        for invalid in [float('nan'), float('inf'), True]:
            row = self.row(0, 6)
            row['valuesAtStart'][0] = invalid
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                inventory.measure([row], 6)

    def test_explicit_boolean_completeness_and_integer_indices_required(self):
        for key, value in [('complete', 'false'), ('complete', 1),
                           ('firstIndex', False), ('endExclusive', 6.0)]:
            row = self.row(0, 6)
            row[key] = value
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                inventory.measure([row], 6)

    def test_unknown_debt_policy_cannot_create_qualified_rows(self):
        row = self.row(0, 6)
        row['debtQualificationPolicy'] = 'unreviewed'
        with self.assertRaises(ValueError):
            inventory.measure([row], 6)

    def test_partial_rows_preserve_feature_specific_coverage(self):
        partial = self.row(2, 6, False)
        partial['valuesAtStart'][1] = None
        result = inventory.measure([self.row(0, 2), partial], 6)
        self.assertEqual(result['featureSessions'], [6, 2, 6, 2, 6, 6, 6, 6, 6])
        self.assertEqual(result['completeSessions'], 2)

    def test_cli_rejects_calendar_rebinding_and_duplicate_sessions(self):
        for dates in [['2026-01-05', '2026-01-05'], ['2026-01-05', '2026-01-06']]:
            with self.subTest(dates=dates), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                row = self.row(0, 2)
                row.update(firstSession='2025-01-02', throughSession='2025-01-03', coveredSessions=2)
                (root / 'rows.jsonl').write_text(json.dumps(row) + '\n')
                (root / 'calendar.json').write_text(json.dumps([{'session': date} for date in dates]))
                result = subprocess.run([
                    sys.executable, SPEC.origin, str(root / 'rows.jsonl'),
                    str(root / 'calendar.json'), str(root / 'output.json')], capture_output=True)
                self.assertNotEqual(result.returncode, 0)
                self.assertFalse((root / 'output.json').exists())

    def test_cli_uses_midpoint_median_for_even_session_count(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            rows = [self.row(0, 1), self.row(1, 2, False)]
            dates = ['2026-01-05', '2026-01-06']
            for row, date in zip(rows, dates):
                row.update(firstSession=date, throughSession=date, coveredSessions=1)
            (root / 'rows.jsonl').write_text(''.join(json.dumps(row) + '\n' for row in rows))
            (root / 'calendar.json').write_text(json.dumps([{'session': date} for date in dates]))
            result = subprocess.run([
                sys.executable, SPEC.origin, str(root / 'rows.jsonl'),
                str(root / 'calendar.json'), str(root / 'output.json')], capture_output=True)
            self.assertEqual(result.returncode, 0, result.stderr)
            output = json.loads((root / 'output.json').read_text())
            self.assertEqual(output['breadth']['median'], 0.5)
