"""Primary-auction evidence must never be chosen by proximity to an expected price."""
import sys, unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from lot2_close_reference import primary_auction_closes

class Lot2CloseReferenceTests(unittest.TestCase):
    def row(self, closes):return {'d':'2020-03-12','c':closes}
    def test_primary_venue_is_selected_even_when_other_venue_is_later(self):
        rows=[self.row([{'x':'P','p':248.11,'s':10,'c':'6','t':'2020-03-12T20:00:00Z'},{'x':'T','p':255.24,'s':10,'c':'6','t':'2020-03-12T20:00:01Z'}])]
        result=primary_auction_closes(rows,'P','2020-03-12','2020-03-12')
        self.assertEqual(result[0]['Close'],248.11)
        self.assertEqual(result[0]['Convention'],'PrimaryExchangeAuction')
    def test_no_primary_print_never_falls_back_to_other_venue(self):
        self.assertEqual(primary_auction_closes([self.row([{'x':'T','p':255.24,'s':10,'c':'6','t':'2020-03-12T20:00:01Z'}])],'P','2020-03-12','2020-03-12'),[])
    def test_conflicting_primary_prints_fail_instead_of_choosing_matching_price(self):
        prints=[{'x':'P','p':p,'s':10,'c':'6','t':'2020-03-12T20:00:00Z'} for p in [248.11,248.12]]
        with self.assertRaises(ValueError):primary_auction_closes([self.row(prints)],'P','2020-03-12','2020-03-12')
    def test_identical_duplicate_prints_are_one_reference(self):
        p={'x':'P','p':248.11,'s':10,'c':'6','t':'2020-03-12T20:00:00Z'}
        self.assertEqual(len(primary_auction_closes([self.row([p,p])],'P','2020-03-12','2020-03-12')),1)
    def test_invalid_prices_timestamps_and_conditions_fail_closed(self):
        base={'x':'P','p':248.11,'s':10,'c':'6','t':'2020-03-12T20:00:00Z'}
        for changes in [{'p':float('nan')},{'p':0},{'s':0},{'c':'O'},{'t':'2020-03-13T20:00:00Z'},{'t':'2020-03-12T20:00:00'}]:
            with self.subTest(changes=changes), self.assertRaises(ValueError):primary_auction_closes([self.row([{**base,**changes}])],'P','2020-03-12','2020-03-12')
    def test_duplicate_days_and_unknown_primary_venue_are_rejected(self):
        with self.assertRaises(ValueError):primary_auction_closes([self.row([]),self.row([])],'P','2020-03-12','2020-03-12')
        with self.assertRaises(ValueError):primary_auction_closes([],'','2020-03-12','2020-03-12')

class CalendarReferenceTests(unittest.TestCase):
    def test_dst_and_early_close_are_normalized_in_new_york(self):
        from lot2_close_reference import calendar_days
        result=calendar_days([{'date':'2024-11-29','open':'09:30','close':'13:00'}],'2024-11-28','2024-11-30')
        self.assertEqual(result[1]['CloseUtc'],'2024-11-29T18:00:00+00:00')
        self.assertIsNone(result[0]['CloseUtc'])
        self.assertEqual(result[0]['ClosureReason'],'AbsentFromProviderCalendar')
    def test_duplicate_and_reversed_sessions_are_rejected(self):
        from lot2_close_reference import calendar_days
        row={'date':'2024-11-29','open':'09:30','close':'13:00'}
        for rows in [[row,row],[{**row,'close':'09:00'}],[]]:
            with self.assertRaises(ValueError):calendar_days(rows,'2024-11-28','2024-11-30')
    def test_listing_transfer_is_effective_from_its_published_date(self):
        from lot2_close_reference import primary_exchange
        instrument={'Exchange':'XNMS','PrimaryVenueTransitions':[{'EffectiveFrom':'2016-02-02','Before':'ARCX','After':'XNMS','Source':'publisher-url'}]}
        self.assertEqual(primary_exchange(instrument,'2016-02-01'),'ARCX')
        self.assertEqual(primary_exchange(instrument,'2016-02-02'),'XNMS')
    def test_ambiguous_listing_transfer_is_rejected(self):
        from lot2_close_reference import primary_exchange
        instrument={'Exchange':'XNMS','PrimaryVenueTransitions':[{'EffectiveFrom':'2016-02-02','Before':'ARCX','After':'XNMS','Source':'a'},{'EffectiveFrom':'2016-02-02','Before':'ARCX','After':'XNMS','Source':'b'}]}
        with self.assertRaises(ValueError):primary_exchange(instrument,'2016-02-01')

class CloseConventionTests(unittest.TestCase):
    def test_equal_prices_do_not_make_different_close_definitions_comparable(self):
        from lot2_close_reference import close_conventions_comparable
        self.assertFalse(close_conventions_comparable(['ExchangeEndOfDay','ConsolidatedDaily'],True))
        self.assertFalse(close_conventions_comparable([None,None],True))
        self.assertFalse(close_conventions_comparable(['unreviewed','unreviewed'],False))
        self.assertTrue(close_conventions_comparable(['PrimaryExchangeAuction','PrimaryExchangeAuction'],True))
        self.assertTrue(close_conventions_comparable([None,None],False))

class AuctionCaptureTests(unittest.TestCase):
    def test_retained_capture_hash_and_final_pagination_are_mandatory(self):
        from lot2_close_reference import read_auction_captures
        import tempfile,json,hashlib
        with tempfile.TemporaryDirectory() as temp:
            root=Path(temp);data={'auctions':{'SPY':[]},'next_page_token':None};raw=json.dumps(data).encode();(root/'auctions-0.json').write_bytes(raw)
            receipt={'Endpoint':'https://data.alpaca.markets/v2/stocks/auctions','Parameters':{'symbols':'SPY','start':'2016-01-01','end':'2026-10-17','feed':'sip','limit':10000,'sort':'asc'},'Status':200,'Sha256':hashlib.sha256(raw).hexdigest()}
            (root/'auctions-0.receipt.json').write_text(json.dumps(receipt))
            self.assertEqual(read_auction_captures(root,['SPY'],'2016-01-01','2026-10-16')[0],{'SPY':[]})
            (root/'auctions-0.json').write_text('{}')
            with self.assertRaises(ValueError):read_auction_captures(root,['SPY'],'2016-01-01','2026-10-16')
            data['next_page_token']='missing';raw=json.dumps(data).encode();receipt['Sha256']=hashlib.sha256(raw).hexdigest();(root/'auctions-0.json').write_bytes(raw);(root/'auctions-0.receipt.json').write_text(json.dumps(receipt))
            with self.assertRaises(ValueError):read_auction_captures(root,['SPY'],'2016-01-01','2026-10-16')

class PrimaryVenueIdentityTests(unittest.TestCase):
    def test_documented_same_venue_codes_preserve_the_original_code(self):
        row={'d':'2016-07-05','c':[{'x':'T','p':94.99,'s':100,'c':'6','t':'2016-07-05T20:00:00Z'}]}
        result=primary_auction_closes([row],['Q','T'],'2016-07-05','2016-07-05')
        self.assertEqual(result[0]['ExchangeCode'],'T')
        self.assertEqual(result[0]['AcceptedVenueCodes'],['Q','T'])
    def test_conflicting_aliases_do_not_allow_price_based_selection(self):
        prints=[{'x':code,'p':price,'s':100,'c':'6','t':'2016-07-05T20:00:00Z'} for code,price in [('Q',94.99),('T',95.04)]]
        with self.assertRaises(ValueError):primary_auction_closes([{'d':'2016-07-05','c':prints}],['Q','T'],'2016-07-05','2016-07-05')
    def test_empty_or_duplicate_venue_code_sets_are_rejected(self):
        for codes in [[],['Q','Q'],['NASDAQ'],['q']]:
            with self.subTest(codes=codes), self.assertRaises(ValueError):primary_auction_closes([],codes,'2016-07-05','2016-07-05')

class SupplementalMinuteTests(unittest.TestCase):
    def test_minute_corroboration_is_not_daily_price_substitution(self):
        from lot2_close_reference import assess_last_regular_minute
        row={'t':'2016-03-31T19:59:00Z','o':48.53,'h':48.54,'l':48.51,'c':48.52,'v':10,'vw':48.53}
        result=assess_last_regular_minute([row],'2016-03-31T20:00:00Z',48.52,.01,.0001)
        self.assertTrue(result['NumericallySupportsPrimary'])
        self.assertFalse(result['EligibleForDailySubstitution'])
        self.assertEqual(result['Convention'],'ConsolidatedLastRegularMinuteClose')
    def test_matching_vwap_is_not_selected_when_close_disagrees(self):
        from lot2_close_reference import assess_last_regular_minute
        row={'t':'2020-07-09T19:59:00Z','o':382.95,'h':383.2,'l':382.59,'c':382.6599,'v':10,'vw':383.01}
        self.assertFalse(assess_last_regular_minute([row],'2020-07-09T20:00:00Z',383.01,.01,.0001)['NumericallySupportsPrimary'])
    def test_missing_or_incomplete_minutes_never_prove_a_close(self):
        from lot2_close_reference import assess_last_regular_minute
        self.assertEqual(assess_last_regular_minute([],'2020-07-09T20:00:00Z',383.01,.01,.0001)['Status'],'MissingMinute')
        row={'t':'2020-07-09T20:00:00Z','o':383.01,'h':383.01,'l':383.01,'c':383.01,'v':10}
        with self.assertRaises(ValueError):assess_last_regular_minute([row],'2020-07-09T20:00:00Z',383.01,.01,.0001)
        with self.assertRaises(ValueError):assess_last_regular_minute([row,row],'2020-07-09T20:00:00Z',383.01,.01,.0001)
