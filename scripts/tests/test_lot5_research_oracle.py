import copy
from decimal import Decimal
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot5_research_oracle import verify_series


class ResearchOracleTests(unittest.TestCase):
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
