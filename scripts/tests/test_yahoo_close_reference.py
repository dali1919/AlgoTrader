"""Yahoo raw captures are current-vintage price references, not historical observations."""
import copy
from datetime import datetime, timezone
import json
from pathlib import Path
import sys
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from yahoo_close_reference import normalize_chart, decide_close, RULE_VERSION


def at(day):
    return int(datetime.fromisoformat(day + 'T14:30:00+00:00').timestamp())


def chart():
    return {'chart': {'error': None, 'result': [{'meta': {'symbol': 'AAPL', 'currency': 'USD', 'exchangeTimezoneName': 'America/New_York', 'dataGranularity': '1d'},
        'timestamp': [at('2020-08-28'), at('2020-08-31')],
        'indicators': {'quote': [{'close': [125, 130]}], 'adjclose': [{'adjclose': [120, 125]}]},
        'events': {'splits': {'split': {'date': at('2020-08-31'), 'numerator': 4, 'denominator': 1}}}}]}}


class YahooCloseReferenceTests(unittest.TestCase):
    def test_forward_split_is_reversed_only_before_effective_session(self):
        rows = normalize_chart(chart(), 'AAPL', '2020-08-28', '2020-08-31')
        self.assertEqual([row['ReferenceClose'] for row in rows], ['500', '130'])
        self.assertEqual([row['SplitFactor'] for row in rows], ['4', '1'])
        self.assertTrue(all(row['AsKnownAtHistoricalSession'] is False for row in rows))

    def test_reverse_split_is_not_inverted_or_applied_on_ex_date(self):
        value = chart(); value['chart']['result'][0]['events']['splits']['split'].update(numerator=1, denominator=4)
        rows = normalize_chart(value, 'AAPL', '2020-08-28', '2020-08-31')
        self.assertEqual([row['ReferenceClose'] for row in rows], ['31.25', '130'])

    def test_adj_close_and_dividends_never_replace_the_price_reference(self):
        value = chart(); value['chart']['result'][0]['events']['dividends'] = {'cash': {'date': at('2020-08-31'), 'amount': 25}}
        self.assertEqual(normalize_chart(value, 'AAPL', '2020-08-28', '2020-08-31')[0]['ReferenceClose'], '500')

    def test_all_captured_later_splits_are_used_even_after_reviewed_window(self):
        rows = normalize_chart(chart(), 'AAPL', '2020-08-28', '2020-08-28')
        self.assertEqual(rows[0]['ReferenceClose'], '500')

    def test_symbol_currency_timezone_and_duplicate_sessions_are_validated(self):
        for field, value in [('symbol', 'OTHER'), ('currency', 'EUR'), ('exchangeTimezoneName', 'UTC'), ('dataGranularity', '1m')]:
            document = chart(); document['chart']['result'][0]['meta'][field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                normalize_chart(document, 'AAPL', '2020-08-28', '2020-08-31')
        document = chart(); document['chart']['result'][0]['timestamp'][1] = at('2020-08-28')
        with self.assertRaises(ValueError):
            normalize_chart(document, 'AAPL', '2020-08-28', '2020-08-31')

    def test_missing_invalid_prices_or_splits_cannot_pass(self):
        for price in (None, -1, 0, float('nan'), float('inf')):
            document = chart(); document['chart']['result'][0]['indicators']['quote'][0]['close'][0] = price
            with self.subTest(price=price), self.assertRaises(ValueError):
                normalize_chart(document, 'AAPL', '2020-08-28', '2020-08-31')
        document = chart(); document['chart']['result'][0]['events']['splits']['split']['denominator'] = 0
        with self.assertRaises(ValueError):
            normalize_chart(document, 'AAPL', '2020-08-28', '2020-08-31')

    def test_misaligned_quote_arrays_are_rejected(self):
        document = chart(); document['chart']['result'][0]['indicators']['quote'][0]['close'].pop()
        with self.assertRaises(ValueError):
            normalize_chart(document, 'AAPL', '2020-08-28', '2020-08-31')

    def test_primary_yahoo_agreement_qualifies_price_despite_alpaca_difference(self):
        result = decide_close('100', '110', '100.005', '.01', '.0001')
        self.assertTrue(result['PriceReferenceQualified'])
        self.assertEqual(result['SelectedProvider'], 'TwelveData')
        self.assertEqual(result['SelectedClose'], '100')
        self.assertFalse(result['AlpacaNumericallyCorroborated'])
        self.assertEqual(result['RuleVersion'], RULE_VERSION)

    def test_primary_yahoo_disagreement_never_falls_back_or_changes_tolerance(self):
        result = decide_close('100', '110', '110', '.01', '.0001')
        self.assertFalse(result['PriceReferenceQualified'])
        self.assertIsNone(result['SelectedProvider'])
        self.assertIsNone(result['SelectedClose'])

    def test_absent_secondary_does_not_invent_an_alpaca_comparison(self):
        result = decide_close('100', None, '100', '.01', '.0001')
        self.assertTrue(result['PriceReferenceQualified'])
        self.assertIsNone(result['AlpacaNumericallyCorroborated'])

    def test_no_automatic_rounding_at_financial_boundary(self):
        self.assertTrue(decide_close('100', '100', '100.01', '.01', '0')['PriceReferenceQualified'])
        self.assertFalse(decide_close('100', '100', '100.010001', '.01', '0')['PriceReferenceQualified'])
