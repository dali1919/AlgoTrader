import unittest
from joint_scope import frontier, training_allowed

class JointScopeTests(unittest.TestCase):
    def test_common_window_does_not_fill_a_hole(self):
        rows=[dict(symbol=s,session=d,complete=not(s=='B' and d=='2')) for s in ['A','B'] for d in ['1','2','3']]
        result=frontier(rows,['1','2','3'])
        self.assertTrue(result)
        self.assertFalse(any(len(r['symbols'])==2 and r['sessions']>1 for r in result))
    def test_missing_observation_is_refused(self):
        with self.assertRaises(ValueError):frontier([dict(symbol='A',session='1',complete=True)],['1','2'])
    def test_duplicate_observation_is_refused(self):
        r=dict(symbol='A',session='1',complete=True)
        with self.assertRaises(ValueError):frontier([r,r],['1'])
    def test_complete_prices_and_ratios_do_not_certify_identity(self):
        self.assertFalse(training_allowed(dict(prices=True,fundamentals=True,identity=False,events=True,chronology=True)))
    def test_missing_gate_is_not_assumed_true(self):
        self.assertFalse(training_allowed(dict(prices=True,fundamentals=True)))
    def test_all_gates_allow_training(self):
        self.assertTrue(training_allowed(dict(prices=True,fundamentals=True,identity=True,events=True,chronology=True)))
