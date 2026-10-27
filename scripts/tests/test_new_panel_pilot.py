import importlib.util
from pathlib import Path
import unittest
import datetime as dt

spec = importlib.util.spec_from_file_location('pilot', Path(__file__).resolve().parents[1] / 'audit-new-panel-pilot.py')
pilot = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pilot)


class NewPanelPilotTests(unittest.TestCase):
    def test_publication_boundary_is_strict_and_uses_new_york(self):
        self.assertFalse(pilot.available('2024-03-08', '2024-03-09T05:00:00+00:00'))
        self.assertTrue(pilot.available('2024-03-08', '2024-03-09T05:00:01+00:00'))
        self.assertFalse(pilot.available('2024-07-01', '2024-07-02T04:00:00+00:00'))

    def test_future_restatement_cannot_replace_known_fact(self):
        rows = [{'start': '2022-01-01', 'end': '2022-12-31', 'filed': f, 'val': v, 'accn': str(v), 'form': '10-K'}
                for f, v in [('2023-02-01', 10), ('2024-02-01', 99)]]
        doc = {'facts': {'us-gaap': {'Revenues': {'units': {'USD': rows}}}}}
        facts = pilot.as_of(doc, '2023-03-01T21:00:00+00:00')
        self.assertEqual(facts['Revenue', '2022-01-01', '2022-12-31']['value'], 10)

    def test_annual_flow_is_usable_without_quarter_reconstruction(self):
        facts = {('Revenue', '2023-01-01', '2023-12-31'): {'value': 100}}
        self.assertEqual(pilot.flow(facts, 'Revenue', '2023-12-31'), 100)

    def test_missing_quarter_does_not_create_ttm_flow(self):
        facts = {('Revenue', '2023-10-01', '2023-12-31'): {'value': 30}}
        self.assertIsNone(pilot.flow(facts, 'Revenue', '2023-12-31'))

    def test_cumulative_cashflow_is_differenced_without_double_counting(self):
        facts = {('CashFlow', '2023-01-01', e): {'value': v, 'filed': '2023-11-01', 'accn': 'a'}
                 for e, v in [('2023-03-31', 10), ('2023-06-30', 25), ('2023-09-30', 40)]}
        out = pilot.normalize(facts)
        self.assertEqual(out['CashFlow', '2023-04-01', '2023-06-30']['value'], 15)
        self.assertEqual(out['CashFlow', '2023-07-01', '2023-09-30']['value'], 15)

    def test_nonstandard_action_is_quarantined(self):
        self.assertTrue(pilot.conventional_split({'numerator': 4, 'denominator': 1}))
        self.assertFalse(pilot.conventional_split({'numerator': 1.04, 'denominator': 1}))

    def test_four_ratios_use_coherent_annual_flows_and_average_assets(self):
        tags = {}
        for tag, values in [('Revenues', [100, 110]), ('NetIncomeLoss', [10, 22]),
                            ('NetCashProvidedByUsedInOperatingActivities', [20, 27.5]), ('Assets', [100, 120])]:
            rows = []
            for year, value in zip([2022, 2023], values):
                row = {'end': f'{year}-12-31', 'filed': f'{year+1}-02-01', 'accn': str(year), 'form': '10-K', 'val': value}
                if tag != 'Assets':
                    row['start'] = f'{year}-01-01'
                rows.append(row)
            tags[tag] = {'units': {'USD': rows}}
        document = {'facts': {'us-gaap': tags}}
        values, status = pilot.feature_values(document, '2024-03-01T21:00:00+00:00', 180)
        for actual, expected in zip(values, [.1, .2, .25, -.05]):
            self.assertAlmostEqual(actual, expected)
        self.assertEqual(pilot.feature_values(document, '2024-08-01T20:00:00+00:00', 180)[1], 'StaleRevenuePeriod')

    def test_entry_ex_date_is_excluded_from_dividend_entitlement(self):
        self.assertAlmostEqual(pilot.cash_return([100, 90, 99], [100, 90, 99], [0, 10, 0], 1, 2), .1)
        self.assertAlmostEqual(pilot.cash_return([100, 90, 99], [100, 90, 99], [0, 10, 0], 0, 2), .1)

    def test_gate_needs_enough_names_dates_and_sectors(self):
        p = {'minimumNames': 15, 'minimumMonthlyDates': 60, 'minimumSectors': 6}
        good = [{'names': 15, 'sectors': 6}] * 60
        self.assertTrue(pilot.feasible(good, p))
        self.assertFalse(pilot.feasible(good[:59], p))
        self.assertFalse(pilot.feasible([{'names': 14, 'sectors': 6}] * 60, p))
        self.assertFalse(pilot.feasible([{'names': 15, 'sectors': 5}] * 60, p))
        self.assertFalse(pilot.feasible([{'names': 19, 'sectors': 9, 'allOutcomesScreenPassed': False}] * 60, p))


if __name__ == '__main__':
    unittest.main()
