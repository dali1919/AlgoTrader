"""Live campaign normalization must preserve conventions and expose discrepancies."""
import sys
from pathlib import Path
import unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from lot2_live_campaign import normalize_twelve, normalize_alpaca, compare_prices, compact_requests


class Lot2LiveCampaignTests(unittest.TestCase):
    def test_annual_windows_are_coalesced_only_below_the_daily_output_cap(self):
        rows=[{'Provider':'TwelveData','Symbol':'SPY','From':'2016-01-01','To':'2026-10-16'}]
        self.assertEqual(len(compact_requests(rows)),1)
        with self.assertRaises(ValueError):compact_requests([{**rows[0],'From':'2000-01-01'}])

    def test_twelve_dates_duplicates_and_out_of_window_rows_are_not_silently_accepted(self):
        row={'datetime':'2016-01-04','open':'100','high':'102','low':'99','close':'101','volume':'5'}
        self.assertEqual(normalize_twelve({'values':[row]},'2016-01-01','2016-01-08')[0]['Close'],101)
        with self.assertRaises(ValueError):normalize_twelve({'values':[row,row]},'2016-01-01','2016-01-08')
        self.assertEqual(normalize_twelve({'values':[row]},'2017-01-01','2017-01-08'),[])

    def test_alpaca_normalizes_exchange_session_and_rejects_invalid_prices(self):
        row={'t':'2016-01-04T05:00:00Z','o':100,'h':102,'l':99,'c':101,'v':5}
        self.assertEqual(normalize_alpaca([row],'2016-01-01','2016-01-08')[0]['Session'],'2016-01-04')
        with self.assertRaises(ValueError):normalize_alpaca([{**row,'l':103}],'2016-01-01','2016-01-08')

    def test_missing_sessions_and_numeric_disagreement_block_comparison(self):
        first=[{'Session':'2016-01-04','Close':100},{'Session':'2016-01-05','Close':100}]
        second=[{'Session':'2016-01-04','Close':110}]
        result=compare_prices(first,second,0.01,0.0001)
        self.assertFalse(result['Accepted'])
        self.assertEqual(result['OnlyPrimary'],['2016-01-05'])
        self.assertEqual(len(result['Discrepancies']),1)

    def test_equal_prices_and_explicit_tolerance_pass_only_for_same_sessions(self):
        rows=[{'Session':'2016-01-04','Close':100}]
        self.assertTrue(compare_prices(rows,rows,0,0)['Accepted'])
        self.assertFalse(compare_prices([],[],0,0)['Accepted'])


if __name__=='__main__':unittest.main()
