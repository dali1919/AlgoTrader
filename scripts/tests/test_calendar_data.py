import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('calendar', Path(__file__).parents[1] / 'qualify-calendar-data.py')
calendar = importlib.util.module_from_spec(spec)
spec.loader.exec_module(calendar)


class CalendarDataTests(unittest.TestCase):
    def test_changed_capture_is_rejected(self):
        with tempfile.TemporaryDirectory() as root:
            path = Path(root) / 'data'
            path.write_text('{}')
            record = dict(path='data', status='Captured', size=2, sha256=calendar.sha(path))
            self.assertEqual(calendar.verify_capture(Path(root), record), path)
            path.write_text('[]')
            with self.assertRaises(ValueError):
                calendar.verify_capture(Path(root), record)

    def test_raw_price_and_qualified_price_must_match(self):
        raw = dict(chart=dict(error=None, result=[dict(meta=dict(symbol='AAPL', currency='USD'), timestamp=[1577917800],
                    indicators=dict(quote=[dict(open=[100], high=[110], low=[90], close=[102])]))]))
        series = dict(Symbol='AAPL', Currency='USD', PriceConvention='SplitAdjustedOHLCNoDividends', Bars=[
            dict(Session='2020-01-01', AvailableAt='2020-01-01T21:00:00+00:00', Open=100, High=110, Low=90, Close=102)])
        # Use the exact independently computed source session.
        date = calendar.dt.datetime.fromtimestamp(1577917800, calendar.dt.timezone.utc).date()
        series['Bars'][0]['Session'] = str(date)
        series['Bars'][0]['AvailableAt'] = f'{date}T21:00:00+00:00'
        self.assertEqual(calendar.verify_prices(raw, series), 1)
        series['Bars'][0]['Close'] = 105
        with self.assertRaises(ValueError):
            calendar.verify_prices(raw, series)
