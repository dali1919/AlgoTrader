import copy
import hashlib
import json
import tempfile
import unittest
from pathlib import Path

import measurement_recovery as recovery


class MeasurementRecoveryTests(unittest.TestCase):
    def setUp(self):
        self.days = ['2024-02-22', '2024-02-23', '2024-02-26', '2024-02-27']
        self.bars = [dict(session=d, availableAt=d+'T21:00:00+00:00',
                          open=100+i, high=104+i, low=99+i, close=102+i)
                     for i, d in enumerate(self.days)]
        self.series = dict(symbol='WMT', currency='USD', priceConvention='SplitAdjustedOHLCNoDividends', bars=self.bars)
        self.quotes = {b['session']: {f:b[f] for f in recovery.FIELDS} for b in self.bars}
        self.document = b'Walmart three-for-one split adjusted February 26, 2024'
        self.event = dict(symbol='WMT', firstExSession='2024-02-26', type='OrdinaryShareSplit', numerator=3,
                          denominator=1, documentSha256=hashlib.sha256(self.document).hexdigest(),
                          requiredText=['three-for-one', 'February 26, 2024'])
        self.markers = [dict(session='2024-02-26', numerator=3, denominator=1)]

    def qualify(self, **changes):
        args=dict(event=self.event, document=self.document, markers=self.markers,
                  series=self.series, quotes=self.quotes, calendar=self.days)
        args.update(changes)
        return recovery.qualify_split(**args)

    def test_ordinary_split_corroborates_every_ohlc_without_readjustment(self):
        before=copy.deepcopy(self.series)
        result=self.qualify()
        self.assertEqual(result['status'], 'QualifiedForFrozenOutcomeSettlement')
        self.assertEqual(result['comparedFields'], 16)
        self.assertEqual(self.series,before)

    def test_distinct_security_distribution_never_admitted_as_split(self):
        event=dict(self.event,type='DistributionOfDistinctSecurity')
        with self.assertRaises(ValueError): self.qualify(event=event)

    def test_document_tampering_is_refused(self):
        with self.assertRaises(ValueError): self.qualify(document=self.document+b'changed')

    def test_document_must_contain_reviewed_claim(self):
        with self.assertRaises(ValueError): self.qualify(event=dict(self.event,requiredText=['not in document']))

    def test_marker_ratio_and_effective_session_must_match(self):
        for markers in [[], self.markers*2, [dict(self.markers[0],numerator=2)], [dict(self.markers[0],session=self.days[1])]]:
            with self.subTest(markers=markers):
                with self.assertRaises(ValueError): self.qualify(markers=markers)

    def test_raw_price_convention_is_refused(self):
        with self.assertRaises(ValueError): self.qualify(series=dict(self.series,priceConvention='Raw'))

    def test_missing_and_duplicate_calendar_sessions_refused(self):
        for calendar in [self.days*2,self.days[::-1],[]]:
            with self.assertRaises(ValueError): self.qualify(calendar=calendar)
        with self.assertRaises(ValueError): self.qualify(series=dict(self.series,bars=self.bars[:-1]))

    def test_duplicate_bar_and_invalid_ohlc_refused(self):
        for bars in [self.bars*2,[dict(b,high=0) for b in self.bars],[dict(b,open=True) for b in self.bars]]:
            with self.assertRaises(ValueError): self.qualify(series=dict(self.series,bars=bars))

    def test_secondary_ohlc_disagreement_blocks_split_admission(self):
        for field in recovery.FIELDS:
            quotes=copy.deepcopy(self.quotes);quotes[self.days[1]][field]+=1
            self.assertEqual(self.qualify(quotes=quotes)['status'],'BlockedPriceDisagreement')

    def test_unknown_extra_marker_is_not_silently_approved(self):
        result=self.qualify(markers=self.markers+[dict(self.markers[0],session=self.days[1])])
        self.assertEqual(result['otherMarkerSessions'],[self.days[1]])

    def test_exact_horizon_next_open_and_multiplicative_cost(self):
        result=recovery.settle(self.days[0],2,self.days,{b['session']:b for b in self.bars},
                               self.quotes,[],[],set(),self.days[-1])
        self.assertEqual(result['entry'],self.days[1]);self.assertEqual(result['exit'],self.days[2])
        self.assertAlmostEqual(result['netReturn'],104/101*.998-1)

    def test_unknown_cut_or_invalid_session_keeps_outcome_missing(self):
        for cuts,invalid,allowed in [([self.days[2]],[],set()),([],[self.days[1]],set()),
                                     ([self.days[1],self.days[2]],[],{self.days[2]})]:
            result=recovery.settle(self.days[0],2,self.days,{b['session']:b for b in self.bars},
                                   self.quotes,cuts,invalid,allowed,self.days[-1])
            self.assertNotEqual(result['status'],'Measured')
            self.assertNotIn('netReturn',result)

    def test_admitted_split_recovers_label_without_changing_prices(self):
        result=recovery.settle(self.days[0],2,self.days,{b['session']:b for b in self.bars},
                               self.quotes,[self.days[2]],[],{self.days[2]},self.days[-1])
        self.assertEqual(result['status'],'Measured')
        self.assertAlmostEqual(result['netReturn'],104/101*.998-1)

    def test_unmatured_or_missing_future_price_never_filled(self):
        for cutoff,bars in [(self.days[1],self.bars),(self.days[-1],self.bars[:2])]:
            result=recovery.settle(self.days[0],2,self.days,{b['session']:b for b in bars},
                                   self.quotes,[],[],set(),cutoff)
            self.assertNotIn('netReturn',result)

    def test_open_or_holding_close_disagreement_blocks_settlement(self):
        for day,field in [(self.days[1],'open'),(self.days[1],'close'),(self.days[2],'close')]:
            quotes=copy.deepcopy(self.quotes);quotes[day][field]+=1
            result=recovery.settle(self.days[0],2,self.days,{b['session']:b for b in self.bars},
                                   quotes,[],[],set(),self.days[-1])
            self.assertEqual(result['status'],'PriceDisagreement')

    def test_high_low_disagreement_remains_separate_from_return_arithmetic(self):
        quotes=copy.deepcopy(self.quotes);quotes[self.days[1]]['high']+=1
        result=recovery.settle(self.days[0],2,self.days,{b['session']:b for b in self.bars},quotes,[],[],set(),self.days[-1])
        self.assertEqual(result['status'],'Measured')
        self.assertEqual(result['intradayDisagreements'],1)

    def test_original_portfolio_members_are_never_replaced(self):
        results={('A','day'):dict(status='Measured',netReturn=.1),('B','day'):dict(status='UnknownEventCut')}
        self.assertIsNone(recovery.portfolio_return(['A','B'],'day',results))
        self.assertEqual(recovery.portfolio_return(['A'],'day',results),.1)

    def test_hash_bound_input_refuses_changed_or_unlisted_file(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);(root/'a').write_bytes(b'original')
            manifest={'a':dict(sha256=hashlib.sha256(b'original').hexdigest(),bytes=8)}
            reader=recovery.BoundReader(root,manifest)
            self.assertEqual(reader.read('a'),b'original')
            (root/'a').write_bytes(b'changed')
            with self.assertRaises(ValueError): reader.read('a')
            with self.assertRaises(ValueError): reader.read('../a')
            with self.assertRaises(ValueError): reader.read('unlisted')

    def test_cli_refuses_existing_output_and_wrong_manifest_before_writing(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder); existing=root/'existing';existing.mkdir()
            with self.assertRaises(ValueError):
                recovery.run(root,root,root/'policy',existing,'wrong')
            (root/'file-manifest.json').write_text('[]')
            with self.assertRaises(ValueError):
                recovery.run(root,root,root/'policy',root/'new','wrong')
            self.assertFalse((root/'new').exists())

    def test_secondary_chart_identity_and_duplicate_dates_are_checked(self):
        chart=dict(chart=dict(error=None,result=[dict(meta=dict(symbol='WMT',currency='USD',dataGranularity='1d',
                    exchangeTimezoneName='America/New_York'),timestamp=[1708612200],
                    indicators=dict(quote=[dict(open=[100],high=[101],low=[99],close=[100])]))]))
        self.assertEqual(len(recovery.yahoo_chart(chart,'WMT')[0]),1)
        with self.assertRaises(ValueError): recovery.yahoo_chart(chart,'SHW')
        chart['chart']['result'][0]['timestamp']*=2
        for values in chart['chart']['result'][0]['indicators']['quote'][0].values(): values*=2
        with self.assertRaises(ValueError): recovery.yahoo_chart(chart,'WMT')


if __name__ == '__main__':
    unittest.main()
