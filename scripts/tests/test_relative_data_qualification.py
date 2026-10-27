import importlib.util
import pathlib
import tempfile
import unittest

spec=importlib.util.spec_from_file_location('qualification', pathlib.Path(__file__).resolve().parents[1]/'qualify-relative-learning-data.py')
qualification=importlib.util.module_from_spec(spec)
spec.loader.exec_module(qualification)

class RelativeDataQualificationTests(unittest.TestCase):
    def test_cash_dividend_is_reinvested_at_ex_date_close(self):
        # One share, a cash distribution of one, reinvestment at a close of 100.
        self.assertAlmostEqual(qualification.cash_return([100,100],[100,100],[0,1],0,1),.01)

    def test_purchase_on_ex_date_does_not_receive_that_dividend(self):
        self.assertAlmostEqual(qualification.cash_return([100,101],[100,100],[10,0],0,1),.01)

    def test_return_starts_at_purchase_open(self):
        self.assertAlmostEqual(qualification.cash_return([110,121],[100,110],[0,0],0,1),.21)

    def test_adjusted_close_multiplier_is_distinct_from_cash_reinvestment(self):
        self.assertAlmostEqual(qualification.expected_adjustment_jump(100,1),100/99)
        self.assertNotAlmostEqual(qualification.expected_adjustment_jump(100,1)-1,.01)

    def test_invalid_dividend_cannot_be_silently_clamped(self):
        with self.assertRaises(ValueError):qualification.cash_return([100,100],[100,100],[0,-1],0,1)

    def test_publication_exactly_at_decision_is_not_eligible(self):
        self.assertFalse(qualification.is_available('2020-01-02T21:00:00+00:00','2020-01-02T21:00:00+00:00'))

    def test_utc_conversion_handles_new_york_daylight_saving(self):
        self.assertEqual(qualification.after_filing_day('2020-06-30'),'2020-07-01T04:00:00+00:00')
        self.assertEqual(qualification.after_filing_day('2020-12-30'),'2020-12-31T05:00:00+00:00')

    def test_ttm_quarters_must_be_contiguous(self):
        facts=[{'Concept':'Revenue','Unit':'USD','PeriodStart':start,'PeriodEnd':end,'Value':v} for start,end,v in [('2019-01-01','2019-03-31',1),('2019-04-01','2019-06-30',2),('2019-07-01','2019-09-30',3),('2019-10-01','2019-12-31',4)]]
        self.assertEqual(qualification.ttm(facts,'Revenue','2019-12-31'),10)
        facts[1]['PeriodStart']='2019-04-02'
        self.assertIsNone(qualification.ttm(facts,'Revenue','2019-12-31'))

    def test_continuing_cashflow_is_not_an_alias_for_total(self):
        self.assertIsNone(qualification.total_cashflow({'OperatingCashFlowContinuing':10}))
        self.assertEqual(qualification.total_cashflow({'OperatingCashFlowContinuing':10,'OperatingCashFlowDiscontinued':-3}),7)
        self.assertEqual(qualification.total_cashflow({'OperatingCashFlow':8,'OperatingCashFlowContinuing':10,'OperatingCashFlowDiscontinued':-3}),8)

    def test_unknown_adjustment_quarantines_only_crossing_windows(self):
        self.assertTrue(qualification.crosses_unexplained([5],2,7))
        self.assertFalse(qualification.crosses_unexplained([5],5,7))
        self.assertFalse(qualification.crosses_unexplained([8],2,7))


class CorporateActionAdmissionTests(unittest.TestCase):
    def test_nonstandard_vendor_split_requires_review(self):
        self.assertFalse(qualification.conventional_split({'numerator':10000,'denominator':4798}))
        self.assertFalse(qualification.conventional_split({'numerator':1046,'denominator':1000}))
        self.assertTrue(qualification.conventional_split({'numerator':3,'denominator':2}))
        self.assertTrue(qualification.conventional_split({'numerator':1,'denominator':3}))

    def test_source_trace_checks_issuer_identity(self):
        fact={'Issuer':'0000000002','Concept':'Assets','PeriodStart':None,'PeriodEnd':'2020-01-01','Version':'a','Value':1,'AvailableFrom':'2020-01-03T05:00:00+00:00'}
        self.assertFalse(qualification.trace_dependency(fact,{('Assets',None,'2020-01-01','a'):(1,'2020-01-02')},'0000000001'))

class InputIntegrityTests(unittest.TestCase):
    def test_purchase_open_must_be_finite(self):
        with self.assertRaises(ValueError):qualification.cash_return([100,101],[float('nan'),100],[0,0],0,1)

    def test_formula_replay_respects_age_cutoff(self):
        self.assertEqual(qualification.formula_values({'AgesDays':[181]}),dict.fromkeys(qualification.FEATURES))

    def test_wrong_source_value_is_rejected(self):
        fact={'Issuer':'0000000001','Concept':'Assets','PeriodStart':None,'PeriodEnd':'2020-01-01','Version':'a','Value':2,'AvailableFrom':'2020-01-03T05:00:00+00:00'}
        self.assertFalse(qualification.trace_dependency(fact,{('Assets',None,'2020-01-01','a'):(1,'2020-01-02')},'0000000001'))

class CaptureIntegrityTests(unittest.TestCase):
    def test_changed_capture_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            path=pathlib.Path(directory)/'capture.json'
            path.write_text('{}')
            with self.assertRaises(ValueError):qualification.verified_json(path,{'sha256':'0'*64})

if __name__=='__main__':unittest.main()
