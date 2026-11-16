import importlib.util
from pathlib import Path
import unittest

spec=importlib.util.spec_from_file_location('audit',Path(__file__).resolve().parents[1]/'audit-market-pilot.py')
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)


class MarketAuditTests(unittest.TestCase):
    def test_SelectReference_FreshSuccessIsPreferredWithoutPriceSelection(self):
        fresh={'status':'RawReferenceCandidate','id':'fresh'}
        old={'status':'RawReferenceCandidate','id':'old','observedAt':'2026-11-16T10:00:00+00:00'}
        self.assertEqual(m.select_reference(fresh,old,'2026-11-16')['id'],'fresh')

    def test_SelectReference_AccessFailureReusesSameDayRetainedCapture(self):
        old={'status':'RawReferenceCandidate','id':'old','observedAt':'2026-11-16T10:00:00+00:00'}
        self.assertEqual(m.select_reference({'status':'Blocked'},old,'2026-11-16')['id'],'old')

    def test_SelectReference_OtherDayIsNotSilentlySubstituted(self):
        fresh={'status':'Blocked'}
        old={'status':'RawReferenceCandidate','observedAt':'2026-11-15T10:00:00+00:00'}
        self.assertEqual(m.select_reference(fresh,old,'2026-11-16'),fresh)

    def test_Compare_AllFourFieldsMustAgree_RejectsCloseOnlyAgreement(self):
        self.assertFalse(m.compare([100,105,95,101],[100,106,95,101]))

    def test_Compare_FixedTolerance_AcceptsWithinBoundary(self):
        self.assertTrue(m.compare([100,100,100,100],[100.019,100.019,100.019,100.019]))

    def test_Compare_InvalidOhlc_RejectsEvenWhenBothSourcesAgree(self):
        self.assertFalse(m.compare([100,99,95,101],[100,99,95,101]))

    def test_Runs_MissingTradingSession_DoesNotCompressCalendar(self):
        days=['2026-10-26','2026-10-27','2026-10-28']
        self.assertEqual(m.runs(days,{days[0],days[2]},set()),[[days[0]],[days[2]]])

    def test_Runs_OffCalendarRowBetweenSessions_BreaksWindow(self):
        days=['2026-10-23','2026-10-26']
        self.assertEqual(m.runs(days,set(days),{'2026-10-24'}),[[days[0]],[days[1]]])

    def test_Identity_ReusedTicker_DoesNotQualifyHistoricalIssuer(self):
        self.assertEqual(m.identity_status('S','0000101830',{'S':'0001583708'}),'CurrentTickerBelongsToDifferentIssuer')


if __name__=='__main__':unittest.main()
