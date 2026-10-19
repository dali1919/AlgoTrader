import copy
import hashlib
import json
from decimal import Decimal
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot5_research_oracle import verify_series, verify_portable_archive


class ResearchOracleTests(unittest.TestCase):
    def test_independent_archive_decode_rejects_tampered_features_and_source_identity(self):
        at = '2020-01-01T00:00:00+00:00'
        reference = {'Family': 'market', 'VersionId': 'v1', 'AvailableAtUtc': at,
                     'ContentHash': hashlib.sha256(b'{}').hexdigest().upper()}
        package = {'SchemaVersion': 1, 'Context': {'Inputs': [reference], 'AsOfUtc': at},
                   'Sources': [{'Reference': reference, 'PayloadJson': '{}'}],
                   'Catalog': {'Id': 'catalog', 'Instruments': [{'Id': 'instrument'}]},
                   'Dataset': {'CatalogVersionId': 'catalog', 'InstrumentId': 'instrument',
                               'FeatureSchema': {'FeatureNames': ['x']}, 'OutcomeDefinition': {'HorizonDays': 2},
                               'Observations': [{'EventId': 'event', 'AsOf': at, 'AvailableAt': at, 'Values': [1]}],
                               'Labels': [{'EventId': 'event', 'AsOf': at, 'OutcomeKnownAt': '2020-01-03T00:00:00+00:00',
                                           'AvailableAt': '2020-01-03T00:00:00+00:00'}]}}
        def encode(value):
            payload = json.dumps(value)
            return json.dumps({'PayloadJson': payload, 'Sha256': hashlib.sha256(payload.encode()).hexdigest().upper()})

        self.assertTrue(verify_portable_archive(encode(package))['Accepted'])
        for defect in ('payload', 'reference', 'future', 'orphan', 'maturity', 'dimension'):
            changed = copy.deepcopy(package)
            if defect == 'payload': changed['Sources'][0]['PayloadJson'] = '{"changed":true}'
            elif defect == 'reference': changed['Sources'][0]['Reference'] = {**reference, 'VersionId': 'changed'}
            elif defect == 'future': changed['Dataset']['Observations'][0]['AvailableAt'] = '2020-01-02T00:00:00Z'
            elif defect == 'orphan': changed['Dataset']['Labels'][0]['EventId'] = 'orphan'
            elif defect == 'maturity': changed['Dataset']['Labels'][0]['OutcomeKnownAt'] = at
            else: changed['Dataset']['Observations'][0]['Values'] = []

            with self.subTest(defect=defect), self.assertRaises(ValueError): verify_portable_archive(encode(changed))
        outer = json.loads(encode(package)); outer['PayloadJson'] += ' '
        with self.assertRaises(ValueError): verify_portable_archive(json.dumps(outer))

    def fixture(self):
        dates = ['2020-02-03', '2020-03-02', '2022-02-01', '2022-03-01', '2022-06-01', '2026-01-02']
        corpus = {'MarketRows': [{'Input': {'Provider': 'TwelveData', 'SourceInstrumentId': 'id',
                                          'TimestampUtc': day + 'T00:00:00Z', 'Close': Decimal('100')}} for day in dates],
                  'Actions': [{'InstrumentId': 'id', 'ExSession': dates[2], 'SplitRatio': '2', 'CashPerOldShare': '2'}]}
        actual = [{'InstrumentId': 'id', 'Symbol': 'ETF',
                   'Prices': [{'Session': day, 'RawClose': Decimal('100')} for day in dates],
                   'Series': [{'Session': day, 'SplitOnlyIndex': Decimal('100' if i < 2 else '200'),
                               'GrossReinvestmentIndex': Decimal('100' if i < 2 else '202')} for i, day in enumerate(dates)]}]
        windows = [{'Id': 'covid', 'From': dates[0], 'To': dates[1]},
                   {'Id': '2022', 'From': dates[2], 'To': dates[4]},
                   {'Id': '2026', 'From': dates[5], 'To': dates[5]}]
        return corpus, actual, {'Symbols': ['ETF']}, windows

    def test_manual_split_cash_and_frozen_windows_reproduce(self):
        report = verify_series(*self.fixture())

        self.assertTrue(report['Accepted'])
        self.assertEqual(report['ComparedSeriesPoints'], 12)
        self.assertEqual(len(report['Windows']), 3)

    def test_reordering_instruments_keeps_fingerprint(self):
        corpus, actual, scope, windows = self.fixture()
        reordered = copy.deepcopy(corpus)
        reordered['MarketRows'].reverse()

        self.assertEqual(verify_series(corpus, actual, scope, windows), verify_series(reordered, actual, scope, windows))

    def test_future_rows_do_not_change_earlier_window_fingerprint(self):
        corpus, actual, scope, windows = self.fixture()
        first = verify_series(corpus, actual, scope, windows)
        corpus['MarketRows'][-1]['Input']['Close'] = Decimal('110')
        actual[0]['Prices'][-1]['RawClose'] = Decimal('110')
        actual[0]['Series'][-1]['SplitOnlyIndex'] = Decimal('220')
        actual[0]['Series'][-1]['GrossReinvestmentIndex'] = Decimal('222.2')

        second = verify_series(corpus, actual, scope, windows)

        self.assertEqual(first['Windows'][0], second['Windows'][0])
        self.assertNotEqual(first['Windows'][-1], second['Windows'][-1])

    def test_changed_wealth_missing_duplicate_or_raw_input_is_rejected(self):
        for defect in ('wealth', 'missing', 'duplicate', 'raw', 'symbol', 'action', 'nan', 'empty-window'):
            with self.subTest(defect=defect):
                corpus, actual, scope, windows = self.fixture()
                if defect == 'wealth': actual[0]['Series'][1]['GrossReinvestmentIndex'] += 1
                elif defect == 'missing': actual[0]['Series'].pop()
                elif defect == 'duplicate': actual.append(copy.deepcopy(actual[0]))
                elif defect == 'raw': actual[0]['Prices'][0]['RawClose'] += 1
                elif defect == 'symbol': actual[0]['Symbol'] = 'OTHER'
                elif defect == 'action': corpus['Actions'].append(copy.deepcopy(corpus['Actions'][0]))
                elif defect == 'nan': actual[0]['Series'][0]['GrossReinvestmentIndex'] = Decimal('NaN')
                else: windows.append({'Id': 'missing', 'From': '2008-01-01', 'To': '2008-12-31'})

                with self.assertRaises(ValueError): verify_series(corpus, actual, scope, windows)
