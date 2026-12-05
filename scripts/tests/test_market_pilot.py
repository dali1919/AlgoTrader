import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('market_pilot', Path(__file__).resolve().parents[1] / 'collect-market-pilot.py')
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)


def page(symbol='AAPL'):
    return {'status':'ok','meta':{'symbol':symbol,'currency':'USD','interval':'1day','type':'Common Stock','exchange_timezone':'America/New_York'},
            'values':[{'datetime':'2026-10-28','open':'10','high':'12','low':'9','close':'11'}]}


class MarketPilotTests(unittest.TestCase):
    def test_ValidatePage_SafeBoundedOhlc_Accepts(self):
        self.assertEqual(m.validate_page(page(),'AAPL','2026-10-26','2026-10-28'),1)

    def test_ValidatePage_WrongSymbol_Rejects(self):
        with self.assertRaises(ValueError):m.validate_page(page('MSFT'),'AAPL','2026-10-26','2026-10-28')

    def test_ValidatePage_DuplicateSession_Rejects(self):
        d=page();d['values']*=2
        with self.assertRaises(ValueError):m.validate_page(d,'AAPL','2026-10-26','2026-10-28')

    def test_ValidatePage_IncoherentOhlc_Rejects(self):
        d=page();d['values'][0]['low']='11'
        with self.assertRaises(ValueError):m.validate_page(d,'AAPL','2026-10-26','2026-10-28')

    def test_ValidatePage_NonfinitePrice_Rejects(self):
        d=page();d['values'][0]['open']='NaN'
        with self.assertRaises(ValueError):m.validate_page(d,'AAPL','2026-10-26','2026-10-28')

    def test_ValidatePage_FutureSession_Rejects(self):
        with self.assertRaises(ValueError):m.validate_page(page(),'AAPL','2026-10-26','2026-10-27')

    def test_ValidatePage_FullPageSignalsPossibleTruncation_Rejects(self):
        with self.assertRaises(ValueError):m.validate_page(page(),'AAPL','2026-10-26','2026-10-28',maximum_rows=1)

    def test_PublicParameters_CredentialsRemoved_PreservesOtherParameters(self):
        self.assertEqual(m.public_parameters({'symbol':'AAPL','apikey':'private'}),{'symbol':'AAPL'})

    def test_Retain_ResponseEchoesCredential_RejectsBeforeWriting(self):
        with tempfile.TemporaryDirectory() as d:
            with self.assertRaises(ValueError):m.retain(Path(d),b'{"echo":"secret-value"}', ['secret-value'])
            self.assertEqual(list(Path(d).iterdir()),[])

    def test_Bounds_EndExclusiveRequestIncludesFinalSession(self):
        self.assertEqual(m.request_bounds('2026-10-26','2026-10-28'),('2026-10-26','2026-10-29'))

    def test_VerifyReceipt_TamperedCapture_Rejects(self):
        with tempfile.TemporaryDirectory() as d:
            p=m.retain(Path(d),b'{}',[]);r={'path':str(p),'sha256':m.digest(b'{}')};p.write_text('changed')
            with self.assertRaises(ValueError):m.verify_receipt(r)


if __name__=='__main__':unittest.main()
