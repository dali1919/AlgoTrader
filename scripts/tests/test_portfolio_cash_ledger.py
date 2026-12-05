import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('cash_ledger', Path(__file__).resolve().parents[1] / 'portfolio-cash-ledger.py')
ledger = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ledger)


class CashLedgerTests(unittest.TestCase):
    def request(self):
        return {'temporalMode': 'HistoricalReconstruction', 'priceBasis': 'Raw', 'capital': '100', 'costBps': '0',
                'decisionDate': '2024-01-02', 'entryDate': '2024-01-03', 'exitDate': '2024-01-05',
                'sessions': ['2024-01-02', '2024-01-03', '2024-01-04', '2024-01-05'],
                'holdings': ['X'], 'qualification': {'X': {'prices': True, 'distributions': True, 'continuity': True, 'sources': ['proof']}},
                'prices': {'X': [{'session': d, 'open': '10', 'close': '10'} for d in ['2024-01-03', '2024-01-04', '2024-01-05']]},
                'actions': [], 'sourceIds': ['proof']}

    def action(self, kind='CashDividend', date='2024-01-04', **kwargs):
        return {'id': 'event', 'symbol': 'X', 'kind': kind, 'date': date, 'sources': ['proof'],
                **({'amount': '1', 'payDate': '2024-01-08'} if kind == 'CashDividend' else {'ratio': '2'}), **kwargs}

    def test_payable_after_sale_remains_a_receivable_then_cash(self):
        request = self.request(); request['actions'] = [self.action()]
        result = ledger.run(request)
        self.assertEqual(result['exitNav'], '110')
        self.assertEqual(result['exitCash'], '100')
        self.assertEqual(result['exitReceivable'], '10')
        self.assertEqual(result['settledCash'], '110')
        self.assertEqual(result['settlementDate'], '2024-01-08')

    def test_entry_ex_date_does_not_receive_cash(self):
        request = self.request(); request['actions'] = [self.action(date='2024-01-03')]
        self.assertEqual(ledger.run(request)['exitNav'], '100')

    def test_exit_ex_date_receives_cash(self):
        request = self.request(); request['actions'] = [self.action(date='2024-01-05')]
        self.assertEqual(ledger.run(request)['exitNav'], '110')

    def test_pre_entry_right_does_not_create_payment_to_new_holder(self):
        request = self.request(); request['actions'] = [self.action(date='2024-01-02', payDate='2024-01-04')]
        self.assertEqual(ledger.run(request)['exitNav'], '100')

    def test_split_preserves_wealth_and_changes_quantity(self):
        request = self.request(); request['actions'] = [self.action('Split')]
        for row in request['prices']['X'][1:]: row['open'] = row['close'] = '5'
        result = ledger.run(request)
        self.assertEqual(result['exitNav'], '100')
        self.assertEqual(result['journal'][1]['positions']['X']['quantity'], '20')

    def test_simultaneous_cash_is_explicitly_per_pre_event_share(self):
        request = self.request(); request['actions'] = [self.action('Split'), self.action(id='cash')]
        for row in request['prices']['X'][1:]: row['open'] = row['close'] = '5'
        self.assertEqual(ledger.run(request)['exitNav'], '110')

    def test_purchase_cost_is_self_financed_and_sale_cost_is_on_proceeds(self):
        request = self.request(); request['costBps'] = '100'
        result = ledger.run(request)
        self.assertAlmostEqual(float(result['exitNav']), 100 / 1.01 * .99, places=10)
        self.assertTrue(all(float(r['cash']) >= -1e-20 for r in result['journal']))

    def test_unqualified_member_prevents_whole_portfolio_result(self):
        for key in ['prices', 'distributions', 'continuity']:
            request = self.request(); request['qualification']['X'][key] = False
            with self.assertRaises(ValueError): ledger.run(request)

    def test_missing_daily_price_cannot_be_forward_filled(self):
        request = self.request(); request['prices']['X'].pop(1)
        with self.assertRaises(ValueError): ledger.run(request)

    def test_negative_or_nonfinite_price_is_rejected(self):
        for value in ['0', '-1', 'NaN', 'Infinity']:
            request = self.request(); request['prices']['X'][1]['close'] = value
            with self.assertRaises(ValueError): ledger.run(request)

    def test_duplicate_event_id_is_rejected(self):
        request = self.request(); request['actions'] = [self.action(), self.action()]
        with self.assertRaises(ValueError): ledger.run(request)

    def test_unknown_event_kind_and_unbound_source_are_rejected(self):
        for changes in [{'kind': 'SpinOff'}, {'sources': ['absent']}]:
            request = self.request(); request['actions'] = [self.action(**changes)]
            with self.assertRaises(ValueError): ledger.run(request)

    def test_missing_pay_date_or_payment_before_entitlement_is_rejected(self):
        for changes in [{'payDate': None}, {'payDate': '2024-01-03'}]:
            request = self.request(); request['actions'] = [self.action(**changes)]
            with self.assertRaises(ValueError): ledger.run(request)

    def test_invalid_split_and_duplicate_sessions_are_rejected(self):
        for changes in [{'actions': [self.action('Split', ratio='0')]}, {'sessions': self.request()['sessions'] + ['2024-01-05']}]:
            request = self.request(); request.update(changes)
            with self.assertRaises(ValueError): ledger.run(request)

    def test_entry_must_be_next_session_and_exit_cannot_precede_it(self):
        for changes in [{'entryDate': '2024-01-04'}, {'exitDate': '2024-01-02'}]:
            request = self.request(); request.update(changes)
            with self.assertRaises(ValueError): ledger.run(request)

    def test_continuity_records_security_change_without_creating_cash(self):
        request = self.request(); request['qualification']['X']['securityId'] = 'old'
        request['actions'] = [self.action('Continuity', ratio='1', predecessor='old', successor='new')]
        result = ledger.run(request)
        self.assertEqual(result['exitNav'], '100')
        self.assertEqual(result['journal'][1]['positions']['X']['securityId'], 'new')

    def test_strict_mode_requires_separate_observed_input_pipeline(self):
        request = self.request(); request['temporalMode'] = 'StrictObservedAsOf'
        with self.assertRaises(ValueError): ledger.run(request)

    def test_dividend_adjusted_closes_cannot_be_treated_as_executable_prices(self):
        request = self.request(); request['priceBasis'] = 'DividendAdjustedClose'
        with self.assertRaises(ValueError): ledger.run(request)

    def test_payment_on_market_holiday_uses_explicit_previous_close_mark(self):
        request = self.request()
        request.update(decisionDate='2024-03-26', entryDate='2024-03-27', exitDate='2024-04-01',
                       sessions=['2024-03-26','2024-03-27','2024-03-28','2024-04-01'])
        request['prices']['X'] = [{'session':d,'open':'10','close':'10'} for d in request['sessions'][1:]]
        request['actions'] = [self.action(date='2024-03-28', payDate='2024-03-29')]
        result = ledger.run(request)
        holiday = next(r for r in result['journal'] if r['date']=='2024-03-29')
        self.assertEqual(holiday['cash'], '10')
        self.assertEqual(holiday['valuationSession'], '2024-03-28')
        self.assertEqual(holiday['valuationStatus'], 'MarketClosedPreviousClose')
        self.assertEqual(result['exitNav'], '110')

    def test_duplicate_cash_terms_under_different_ids_cannot_double_count(self):
        request = self.request(); request['actions'] = [self.action(), self.action(id='other')]
        with self.assertRaises(ValueError): ledger.run(request)

    def test_registered_holding_horizon_cannot_be_shortened(self):
        request = self.request(); request['holdingSessions'] = 63
        with self.assertRaises(ValueError): ledger.run(request)

    def test_real_source_byte_tampering_is_rejected_before_execution(self):
        import hashlib
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); source = root / 'source.json'; source.write_text('{"value":1}')
            request = self.request(); request['sources'] = [{'id':'proof','path':source.name,'sha256':hashlib.sha256(source.read_bytes()).hexdigest()}]
            manifest = root / 'input.json'; manifest.write_text(json.dumps(request))
            self.assertEqual(ledger.load_verified(manifest)['sourceIds'], ['proof'])
            source.write_text('{"value":2}')
            with self.assertRaises(ValueError): ledger.load_verified(manifest)


if __name__ == '__main__':
    unittest.main()
