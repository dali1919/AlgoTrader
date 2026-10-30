import unittest
from history_quality import qualify_rows

def row(date,close='10'):
    return dict(datetime=date,open='10',high='11',low='9',close=close,volume='100')

class QualityTests(unittest.TestCase):
    def test_missing_session_is_not_compressed(self):
        self.assertEqual(qualify_rows([row('2005-01-03')],['2005-01-03','2005-01-04'])['status'],'MissingSessions')
    def test_closed_exchange_date_is_explicitly_excluded(self):
        self.assertEqual(qualify_rows([row('2005-01-03'),row('2005-01-01')],['2005-01-03'])['excluded'],['2005-01-01'])
    def test_invalid_expected_bar_is_quarantined(self):
        self.assertEqual(qualify_rows([row('2005-01-03','100')],['2005-01-03'])['status'],'InvalidOhlcv')
    def test_duplicate_is_not_silently_overwritten(self):
        self.assertEqual(qualify_rows([row('2005-01-03'),row('2005-01-03')],['2005-01-03'])['status'],'DuplicateSessions')
    def test_no_calendar_cannot_pass(self):
        self.assertEqual(qualify_rows([],[])['status'],'CalendarRequired')
    def test_complete_scope_passes(self):
        self.assertEqual(qualify_rows([row('2005-01-03')],['2005-01-03'])['status'],'Complete')
    def test_excluded_bar_does_not_repair_a_missing_expected_session(self):
        self.assertEqual(qualify_rows([row('2005-01-01')],['2005-01-03'])['status'],'MissingSessions')
