import datetime as dt
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('expanded_analysis', Path(__file__).resolve().parents[1] / 'analyze-expanded-learning.py')
analysis = importlib.util.module_from_spec(spec); spec.loader.exec_module(analysis)


class ExpandedAnalysisTests(unittest.TestCase):
    def test_registered_population_excludes_warmup_history_folds_and_immature_labels(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory); start = dt.datetime(2006, 1, 1, tzinfo=dt.timezone.utc)
            stamp = lambda day: (start + dt.timedelta(days=day)).isoformat()
            prices = root / 'prices.json'; prices.write_text(json.dumps([dict(Symbol='AAPL', Bars=[dict(AvailableAt=stamp(i)) for i in range(240)])]))
            plan = dict(PriceSeriesPath=str(prices), ObservationStart=stamp(225), EvaluationCutoff=stamp(235),
                        Horizons=[dict(HorizonSessions=2)], Folds=[dict(TestStart=stamp(219), TestEnd=stamp(224), IsOofHistoryOnly=True),
                                                                 dict(TestStart=stamp(224), TestEnd=stamp(235))])
            self.assertEqual(analysis.registered_test_counts(plan), {'AAPL': 9})

    def test_streaming_snapshot_reader_handles_large_objects(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'array.json'; rows = [dict(Symbol='AAPL', Value='x' * 300000), dict(Symbol='IBM')]
            path.write_text(json.dumps(rows)); self.assertEqual(list(analysis.json_array(path)), rows)


if __name__ == '__main__': unittest.main()
