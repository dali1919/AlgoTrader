import copy
import hashlib
import json
from pathlib import Path
import tempfile
import unittest

import measurement_resolution as resolution


class MeasurementResolutionTests(unittest.TestCase):
    def setUp(self):
        self.days = ['2016-09-28', '2016-09-29', '2016-09-30', '2016-10-03']
        self.bars = {d: dict(open=100, high=103, low=98, close=100) for d in self.days}
        self.quotes = copy.deepcopy(self.bars)
        self.event = dict(parent='APD', child='VSM', childSecurityId='SEC:1660690:NYSE:VSM:2016',
                          firstExSession=self.days[-1], numerator=1, denominator=2,
                          vendorNumerator=1081, vendorDenominator=1000)
        self.child = dict(session=self.days[-1], securityId=self.event['childSecurityId'],
                          currency='USD', field='close', value=28, independentValue=28)

    def ledger(self, **changes):
        args = dict(decision=self.days[0], horizon=3, calendar=self.days, bars=self.bars,
                    quotes=self.quotes, event=self.event, child=self.child, cutoff=self.days[-1],
                    cuts=[self.days[-1]], invalid=[])
        args.update(changes)
        return resolution.distribution_ledger(**args)

    def test_capital_distribution_reverses_synthetic_factor_before_adding_child(self):
        result = self.ledger()
        self.assertEqual(result['status'], 'Measured')
        self.assertAlmostEqual(result['netReturn'], (100 + .5*28)/(100*1.081)*.998-1)
        self.assertAlmostEqual(result['ledger']['entryParentPrice'], 108.1)
        self.assertEqual(result['ledger']['childUnits'], 1)
        self.assertEqual(result['ledger']['parentUnits'], 2)
        self.assertNotAlmostEqual(result['netReturn'], 114/100*.998-1)

    def test_child_identity_currency_date_and_field_cannot_be_substituted(self):
        for key, value in [('securityId','new-company'),('session',self.days[-2]),('currency','EUR'),('field','vwap')]:
            with self.subTest(key=key):
                with self.assertRaises(ValueError): self.ledger(child=dict(self.child, **{key:value}))

    def test_one_quote_only_is_reference_value_not_certified_measurement(self):
        child = dict(self.child, independentValue=None)
        result = self.ledger(child=child)
        self.assertEqual(result['status'], 'AwaitingIndependentChildQuote')
        self.assertNotIn('netReturn', result)
        self.assertIn('referenceNetReturn', result)

    def test_conflicting_independent_child_quote_stays_blocked(self):
        result = self.ledger(child=dict(self.child, independentValue=29))
        self.assertEqual(result['status'], 'ChildPriceDisagreement')
        self.assertNotIn('netReturn', result)

    def test_unknown_cut_or_invalid_parent_day_stays_blocked(self):
        for changes in [dict(cuts=self.days[1:]), dict(invalid=[self.days[1]])]:
            with self.subTest(changes=changes):
                self.assertNotEqual(self.ledger(**changes)['status'], 'Measured')

    def test_parent_open_or_any_held_close_disagreement_is_not_bypassed(self):
        for day,field in [(self.days[1],'open'),(self.days[1],'close'),(self.days[-1],'close')]:
            quotes = copy.deepcopy(self.quotes); quotes[day][field] += 1
            self.assertEqual(self.ledger(quotes=quotes)['status'], 'PriceDisagreement')

    def test_unmatured_or_missing_parent_price_is_not_filled(self):
        self.assertEqual(self.ledger(cutoff=self.days[-2])['status'], 'UnmaturedAtCutoff')
        bars = dict(self.bars); del bars[self.days[1]]
        self.assertEqual(self.ledger(bars=bars)['status'], 'MissingSession')

    def test_open_on_ex_date_receives_no_distribution(self):
        result = self.ledger(decision=self.days[-2], horizon=1)
        self.assertEqual(result['status'], 'Measured')
        self.assertAlmostEqual(result['netReturn'], -.002)
        self.assertEqual(result['ledger']['childUnits'], 0)

    def test_original_quotes_are_immutable(self):
        before = copy.deepcopy((self.bars,self.quotes,self.child))
        self.ledger()
        self.assertEqual(before, (self.bars,self.quotes,self.child))

    def test_adjudication_can_select_either_feed_without_optimizing_return(self):
        for reference,expected in [(100,'CorroboratedPrimary'),(101,'CorroboratedSecondary')]:
            value = resolution.adjudicate_open(100,101,reference)
            self.assertEqual(value['status'],expected)
            self.assertEqual(value['acceptedOpen'],reference)

    def test_third_fractional_cent_reference_does_not_relax_agreement_tolerance(self):
        value = resolution.adjudicate_open(166.67,166.97999572753906,166.975)
        self.assertEqual(value['status'],'ReferenceOnly')
        self.assertNotIn('acceptedOpen',value)

    def test_bad_reference_prices_are_refused(self):
        for bad in [True,0,-1,float('nan'),float('inf')]:
            with self.assertRaises(ValueError): resolution.adjudicate_open(100,101,bad)

    def test_q4_parser_rejects_duplicates_and_invalid_ohlc(self):
        row = dict(HistoricalDate='10/03/2016 05:00:00',Open=25,High=29,Low=24,Last=28)
        self.assertEqual(resolution.q4_quotes({'GetStockQuoteHistoricalListResult':[row]})['2016-10-03']['close'],28)
        for rows in [[row,row],[dict(row,High=27)]]:
            with self.assertRaises(ValueError): resolution.q4_quotes({'GetStockQuoteHistoricalListResult':rows})

    def test_incoherent_reference_open_is_quarantined_even_when_second_feed_matches(self):
        data = dict(GetStockQuoteHistoricalListResult=[dict(HistoricalDate='02/09/2017 06:00:00',
                    High=109.58,Low=107.23,Open=106.98,Last=108.11)])
        result = resolution.adjudicate_reference(107.23,106.98,data,'2017-02-09')
        self.assertEqual(result['status'],'InvalidReferenceData')
        self.assertNotIn('acceptedOpen',result)

    def test_missing_reference_session_cannot_fill_an_entry_open(self):
        result = resolution.adjudicate_reference(100,101,dict(GetStockQuoteHistoricalListResult=[]),'2017-02-09')
        self.assertEqual(result['status'],'MissingReferenceSession')
        self.assertNotIn('acceptedOpen',result)

    def test_archive_identity_uses_exact_symbol_row_not_an_unrelated_name_match(self):
        metadata = b'Symbol,Security Name,Listing Exchange\nOTHER,Apergy Corporation,N\nAPY,Wrong Company,N\n'
        with self.assertRaises(ValueError):
            resolution.archive_quotes(b'Date,Open,High,Low,Close,Adj Close\n2018-07-05,39,40,38,38.75,30\n',
                                      metadata,dict(symbol='APY',name='Apergy Corporation'))

    def test_archive_uses_close_and_never_dividend_adjusted_close(self):
        data = b'Date,Open,High,Low,Close,Adj Close\n2018-07-05,39,40,38,38.75,30\n'
        meta = b'Symbol,Security Name,Listing Exchange\nAPY,Apergy Corporation Common Stock,N\n'
        result = resolution.archive_quotes(data,meta,dict(symbol='APY',name='Apergy Corporation'))
        self.assertEqual(result['2018-07-05']['close'],38.75)

    def test_cli_refuses_existing_output_and_unreviewed_policy_before_data_read(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); policy = root/'policy.json'; policy.write_text('{}')
            with self.assertRaises(ValueError):
                resolution.run(root,root,policy,root,policy,root,'wrong','wrong')
            with self.assertRaises(ValueError):
                resolution.run(root,root,policy,root,policy,root/'new','wrong','wrong')
            self.assertFalse((root/'new').exists())

    def test_resolution_input_is_hash_bound_and_cannot_escape_root(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder); (root/'quote').write_bytes(b'quote')
            manifest={'quote':dict(bytes=5,sha256=hashlib.sha256(b'quote').hexdigest(),url='https://issuer.example/quote')}
            source=resolution.evidence_reader(root,manifest)
            self.assertEqual(source.read('quote'),b'quote')
            (root/'quote').write_bytes(b'changed')
            with self.assertRaises(ValueError): source.read('quote')
            with self.assertRaises(ValueError): source.read('../quote')


if __name__ == '__main__':
    unittest.main()
