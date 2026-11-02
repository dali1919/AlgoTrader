import copy
import csv
import io
import unittest

import measurement_resolution as resolution


class MeasurementClosureTests(unittest.TestCase):
    def setUp(self):
        self.header='ticker,date,open,high,low,close,volume,ex-dividend,split_ratio,adj_open,adj_high,adj_low,adj_close,adj_volume'
        self.line='ANTM,2017-03-10,166.67,167.59,165.37,166.41,1098066.0,0.0,1.0,165.495,166.408,164.204,165.237,1098066.0'
        values=dict(zip(self.header.split(','),next(csv.reader([self.line]))))
        self.archive=dict(archiveSha256='a'*64,payloadSha256='b'*64,header=self.header,
                          rows=[dict(symbol='ANTM',session='2017-03-10',lineNumber=899164,rawLine=self.line,values=values)])
        self.primary=dict(open=166.67,high=167.59,low=165.37,close=166.41)
        self.prior=dict(status='ReferenceOnly',primary=166.67,secondary=166.9799957,referenceOpen=166.975)
        self.identity=dict(symbol='TLN',validFrom='2015-06-02',validThrough='2016-12-05')
        self.quiver=dict(ticker='TLN',first_date='2015-06-02',trading_days=3,premium=False,
                         rows=[['2015-06-02',18,20,17,19,900,1000,''],
                               ['2015-07-06',16.92,17.56,16.9104,17.31,901,2814868,''],
                               ['2026-10-30',337.93,344.39,335,343.12,902,865393,'']])

    def test_wiki_uses_original_raw_ohlc_not_adjusted_fields(self):
        quotes=resolution.wiki_quotes(self.archive,'ANTM')
        self.assertEqual(quotes['2017-03-10']['open'],166.67)
        self.assertEqual(quotes['2017-03-10']['close'],166.41)

    def test_wiki_duplicate_date_or_inconsistent_original_line_is_refused(self):
        for change in ['duplicate','line','date','symbol','receipt']:
            data=copy.deepcopy(self.archive)
            if change=='duplicate':data['rows']*=2
            elif change=='line':data['rows'][0]['values']['open']='166.98'
            elif change=='date':data['rows'][0]['session']='2017-03-09'
            elif change=='symbol':data['rows'][0]['symbol']='ELV'
            else:data['archiveSha256']='not-a-checksum'
            with self.subTest(change=change):
                with self.assertRaises(ValueError):resolution.wiki_quotes(data,'ANTM')

    def test_archived_reference_corroborates_all_four_primary_fields_and_retains_conflict(self):
        quotes=resolution.wiki_quotes(self.archive,'ANTM')
        result=resolution.adjudicate_archived_open(self.primary,166.9799957,quotes,'2017-03-10',self.prior)
        self.assertEqual(result['acceptedOpen'],166.67)
        self.assertEqual(result['status'],'CorroboratedPrimary')
        self.assertEqual(result['originalReference'],self.prior)
        self.assertEqual(result['archiveComparedFields'],4)

    def test_archived_open_alone_cannot_override_a_conflicting_close(self):
        quotes=resolution.wiki_quotes(self.archive,'ANTM');quotes['2017-03-10']['close']+=1
        result=resolution.adjudicate_archived_open(self.primary,166.9799957,quotes,'2017-03-10',self.prior)
        self.assertEqual(result['status'],'ArchivePriceDisagreement')
        self.assertNotIn('acceptedOpen',result)

    def test_quiver_uses_raw_close_and_excludes_reused_ticker_vintage(self):
        quotes=resolution.quiver_quotes(self.quiver,self.identity)
        self.assertEqual(quotes['2015-07-06']['close'],17.31)
        self.assertNotIn('2026-10-30',quotes)

    def test_quiver_wrong_ticker_duplicate_session_and_bad_ohlc_are_refused(self):
        for change in ['symbol','duplicate','ohlc','date','count']:
            data=copy.deepcopy(self.quiver)
            if change=='symbol':data['ticker']='TLNE'
            elif change=='duplicate':data['rows'].append(data['rows'][0]);data['trading_days']+=1
            elif change=='ohlc':data['rows'][1][4]=25
            elif change=='date':data['rows'][1][0]='not-a-date'
            else:data['trading_days']-=1
            with self.subTest(change=change):
                with self.assertRaises(ValueError):resolution.quiver_quotes(data,self.identity)

    def test_closure_requires_every_mature_cohort_all_five_windows_and_all_21_opens(self):
        cohorts=[dict(status='PairedMeasured') for _ in range(51)]+[dict(status='UnmaturedAtCutoff')]
        opens=[dict(acceptedOpen=100,status='CorroboratedPrimary') for _ in range(21)]
        ledgers=[dict(settlement=dict(status='Measured')) for _ in range(5)]
        result=resolution.measurement_closure(cohorts,opens,ledgers)
        self.assertTrue(result['closed'])
        self.assertEqual(result['measuredMatureCohorts'],51)
        self.assertEqual(result['unmaturedCohorts'],1)
        self.assertFalse(result['point3Started'])
        for c,o,l in [(cohorts[:-1],opens,ledgers),(cohorts,opens[:-1],ledgers),
                      (cohorts,opens,ledgers[:-1]),([],[],[])]:
            self.assertFalse(resolution.measurement_closure(c,o,l)['closed'])
        cohorts[0]['status']='UnverifiableSelectedTarget'
        self.assertFalse(resolution.measurement_closure(cohorts,opens,ledgers)['closed'])

    def test_reference_only_or_invalid_open_cannot_pass_closure(self):
        cohorts=[dict(status='PairedMeasured') for _ in range(51)]+[dict(status='UnmaturedAtCutoff')]
        for status in ['ReferenceOnly','InvalidReferenceData']:
            opens=[dict(acceptedOpen=100,status='CorroboratedPrimary') for _ in range(20)]+[dict(status=status)]
            result=resolution.measurement_closure(cohorts,opens,[dict(settlement=dict(status='Measured')) for _ in range(5)])
            self.assertFalse(result['closed'])


if __name__ == '__main__':
    unittest.main()
