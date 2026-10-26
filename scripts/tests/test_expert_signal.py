import importlib.util
from pathlib import Path
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location('expert_signal', Path(__file__).parents[1] / 'experiment-expert-signal.py')
m = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(m)


class ExpertSignalTests(unittest.TestCase):
    def row(self, day, label, symbol='DEV', known=None, features=None):
        return dict(Symbol=symbol, DecisionAt=f'2019-01-{day:02d}T21:00:00+00:00',
                    LabelAvailableAt=known or f'2019-02-{day:02d}T21:00:00+00:00',
                    Class=label, Features=features or [day / 100, day / 100, .01])

    def test_partition_rejects_external_duplicates_and_purges_boundary(self):
        rows = [self.row(1, 0), self.row(2, 1, known='2020-01-01T00:00:00+00:00'),
                dict(self.row(3, 2), DecisionAt='2020-02-01T21:00:00+00:00', LabelAvailableAt='2020-03-01T21:00:00+00:00')]
        train, validation = m.partitions(rows, ['DEV'], '2020-01-01T00:00:00+00:00', '2021-01-01T00:00:00+00:00')
        self.assertEqual(len(train), 1)
        self.assertEqual(len(validation), 1)
        with self.assertRaises(ValueError):
            m.partitions(rows + [self.row(4, 1, 'EXTERNAL')], ['DEV'], '2020-01-01', '2021-01-01')
        with self.assertRaises(ValueError):
            m.partitions(rows + [rows[0]], ['DEV'], '2020-01-01', '2021-01-01')

    def test_prior_and_momentum_are_global_date_weighted_and_smoothed(self):
        rows = [self.row(1, 0, features=[0, -.1, .01]), self.row(1, 0, 'SECOND', features=[0, -.1, .01]),
                self.row(2, 2, features=[0, .1, .01])]
        model = m.fit_counts(rows)
        self.assertEqual(model['Prior'], [.4, .2, .4])
        self.assertEqual(m.count_forecast(model, [0, 0, .01]), [1/3] * 3)
        self.assertEqual(m.count_forecast(model, [0, -.1, .01]), [.5, .25, .25])

    def test_linear_fit_learns_training_only_normalization_and_fixed_three_classes(self):
        rows = [self.row(i % 28 + 1, i % 3, str(i), features=[(i % 3 - 1)*4, (i % 3 - 1)*3, .01]) for i in range(90)]
        model = m.fit_linear(rows, .01)
        values = m.predict_linear(model, [[-4,-3,.01], [0,0,.01], [4,3,.01]])
        self.assertEqual([max(range(3), key=p.__getitem__) for p in values], [0,1,2])
        self.assertAlmostEqual(model['Mean'][0], 0)
        self.assertTrue(all(abs(sum(p)-1) < 1e-12 for p in values))
        with self.assertRaises(ValueError):
            m.fit_linear([dict(row, Class=0) for row in rows], .01)

    def test_selection_uses_only_validation_and_deterministic_ties(self):
        rows = [dict(self.row(1,0), Forecasts={'Uniform':[1/3]*3, 'HistoricalPrior':[.8,.1,.1]})]
        self.assertEqual(m.select_baseline(rows)[0], 'HistoricalPrior')
        rows[0]['Class'] = 2
        self.assertEqual(m.select_baseline(rows)[0], 'Uniform')

    def test_temperature_inversion_and_probability_guards(self):
        original = [.1,.2,.7]
        for temperature in [.05,1,5]:
            calibrated = m.temperature(original, temperature)
            actual = m.temperature(calibrated, 1/temperature)
            self.assertTrue(all(abs(a-b)<1e-12 for a,b in zip(original,actual)))
        with self.assertRaises(ValueError):
            m.temperature([.2,.2,.2], 1)
        with self.assertRaises(ValueError):
            m.temperature([.1,.2,.7], 0)

    def test_cluster_bootstrap_preserves_common_market_dates_and_issuer_dependence(self):
        rows = [dict(Symbol=symbol, Fold='f', DecisionAt=f'2020-01-{day:02d}', Class=0,
                     Forecasts={'HistoricalPrior':[.3,.3,.4], 'Expert':[.6,.2,.2]})
                for day in range(1,9) for symbol in ['A','B']]
        result = m.uncertainty(rows, 'Expert', 'HistoricalPrior', 50, 3, 19, 3)
        self.assertAlmostEqual(result['JointBonferroniInterval'][0], result['JointBonferroniInterval'][1])
        self.assertGreater(result['JointBonferroniInterval'][0], 0)
        rows[-1]['DecisionAt'] = '2020-01-01'
        with self.assertRaises(ValueError):
            m.uncertainty(rows, 'Expert', 'HistoricalPrior', 50, 3, 19, 3)

    def test_market_rows_preserve_json_serializable_labels_and_next_open_costs(self):
        import datetime as dt
        import json
        start = dt.datetime(2010,1,1,21,tzinfo=dt.timezone.utc)
        bars = [dict(AvailableAt=(start+dt.timedelta(days=i)).isoformat(), Open=100, Close=102+i*.01) for i in range(300)]
        request = dict(ObservationStart=start.isoformat(), EvaluationCutoff=(start+dt.timedelta(days=400)).isoformat(),
                       Horizons=[dict(HorizonSessions=63,RoundTripCostBps=20,BoundaryRule='UpperInclusive',Boundaries=[-.05,.05])])
        rows = m.market_rows([dict(Symbol='DEV',Currency='USD',PriceConvention='SplitAdjustedOHLCNoDividends',Bars=bars)],request)
        self.assertEqual(len(rows),18)
        self.assertEqual(rows[0]['LabelAvailableAt'],bars[282]['AvailableAt'])
        self.assertEqual(rows[0]['Class'],1)
        self.assertTrue(json.dumps(rows))

    def test_integrity_rejects_changed_input_and_gate_requires_stability(self):
        with tempfile.TemporaryDirectory() as root:
            path = Path(root) / 'input'
            path.write_text('original')
            expected = m.sha(path)
            m.verify_hash(path, expected)
            path.write_text('changed')
            with self.assertRaises(ValueError):
                m.verify_hash(path, expected)
        self.assertFalse(m.passes_gate(.001, -.001, 4, 6, [.0001,.02], .001))
        self.assertTrue(m.passes_gate(.01, .001, 4, 6, [.0001,.02], .01))
        self.assertFalse(m.passes_gate(.01, .001, 3, 6, [.0001,.02], .01))
