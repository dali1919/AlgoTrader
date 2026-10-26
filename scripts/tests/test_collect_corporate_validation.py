import importlib.util
from pathlib import Path
import unittest
spec = importlib.util.spec_from_file_location('collector', Path(__file__).resolve().parents[1] / 'collect-corporate-validation.py')
collector = importlib.util.module_from_spec(spec)
spec.loader.exec_module(collector)

class PriceQualificationTests(unittest.TestCase):
    def fixture(self):
        return {'chart': {'result': [{'meta': {'symbol': 'MSFT', 'currency': 'USD'}, 'timestamp': [1451932200], 'indicators': {'quote': [{'open': [54.8], 'high': [55.4], 'low': [54.5], 'close': [54.8]}]}}], 'error': None}}

    def test_invalid_ohlc_fails(self):
        data = self.fixture()
        data['chart']['result'][0]['indicators']['quote'][0]['low'] = [60]
        with self.assertRaises(ValueError):
            collector.qualify_prices(data, 'MSFT')

    def test_duplicate_session_fails(self):
        data = self.fixture()
        result = data['chart']['result'][0]
        result['timestamp'] *= 2
        for values in result['indicators']['quote'][0].values():
            values *= 2
        with self.assertRaises(ValueError):
            collector.qualify_prices(data, 'MSFT')

    def test_wrong_symbol_fails(self):
        with self.assertRaises(ValueError):
            collector.qualify_prices(self.fixture(), 'AAPL')

    def test_conservative_availability_and_unqualified_volume(self):
        row = collector.qualify_prices(self.fixture(), 'MSFT')['Bars'][0]
        self.assertEqual(row['AvailableAt'], '2016-01-04T21:00:00+00:00')
        self.assertIsNone(row['Volume'])
        self.assertFalse(row['VolumeQualified'])

if __name__ == '__main__':
    unittest.main()
