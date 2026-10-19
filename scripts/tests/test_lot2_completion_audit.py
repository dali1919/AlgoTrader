"""Boundary tests for current-vintage evidence preparation, not certification."""
from pathlib import Path
import sys
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot2_completion_audit import normalize_actions, compare_calendar, factor_inventory


def chart():
    return {'meta': {'symbol': 'TEST', 'currency': 'USD', 'exchangeTimezoneName': 'America/New_York', 'dataGranularity': '1d'},
            'timestamp': [1577975400, 1578061800],
            'indicators': {'quote': [{'close': [10, 11]}], 'adjclose': [{'adjclose': [9, 10]}]},
            'events': {}}


class CompletionAuditTests(unittest.TestCase):
    def test_actions_reverse_later_split_and_preserve_exdate_units(self):
        data = chart()
        data['events'] = {'splits': {'a': {'date': 1578061800, 'numerator': 4, 'denominator': 1}},
                          'dividends': {'b': {'date': 1577975400, 'amount': 0.25}, 'c': {'date': 1578061800, 'amount': 0.3}}}
        rows = normalize_actions(data, 'I', '2020-01-02', '2020-01-03')
        self.assertEqual(rows[0]['CashPerOldShare'], '1.00')
        self.assertEqual(rows[1]['CashPerOldShare'], '1.2')
        self.assertEqual(rows[1]['SplitRatio'], '4')

    def test_reverse_split_restores_historical_cash(self):
        data = chart()
        data['events'] = {'splits': {'a': {'date': 1578061800, 'numerator': 1, 'denominator': 4}},
                          'dividends': {'b': {'date': 1577975400, 'amount': 4}}}
        self.assertEqual(normalize_actions(data, 'I', '2020-01-02', '2020-01-03')[0]['CashPerOldShare'], '1.00')

    def test_duplicate_cash_events_cannot_overwrite(self):
        data = chart()
        data['events'] = {'dividends': {'a': {'date': 1577975400, 'amount': 1}, 'b': {'date': 1577975400, 'amount': 2}}}
        with self.assertRaises(ValueError):
            normalize_actions(data, 'I', '2020-01-02', '2020-01-03')

    def test_calendar_compares_instants_and_missing_sessions(self):
        actual = [{'Date': '2020-01-02', 'OpenUtc': '2020-01-02T14:30:00Z', 'CloseUtc': '2020-01-02T21:00:00Z'}]
        self.assertEqual(compare_calendar(actual, actual), [])
        changed = [dict(actual[0], CloseUtc='2020-01-02T18:00:00Z')]
        self.assertEqual(len(compare_calendar(actual, changed)), 1)
        self.assertEqual(len(compare_calendar(actual, [])), 1)

    def test_factor_inventory_is_current_capture_not_historical_known(self):
        rows = factor_inventory(chart(), 'I', '2020-01-02', '2020-01-03', 'a' * 64, '2026-10-19T07:00:00Z')
        self.assertEqual(rows[0]['QuotedToAdjustedFactor'], '0.9')
        self.assertFalse(rows[0]['AsKnownAtHistoricalSession'])
        self.assertNotIn('PublishedAtUtc', rows[0])
        self.assertEqual(rows[0]['CapturedAtUtc'], '2026-10-19T07:00:00Z')

    def test_invalid_adjusted_prices_rejected(self):
        data = chart()
        data['indicators']['adjclose'][0]['adjclose'][0] = 0
        with self.assertRaises(ValueError):
            factor_inventory(data, 'I', '2020-01-02', '2020-01-03', 'a' * 64, '2026-10-19T07:00:00Z')
