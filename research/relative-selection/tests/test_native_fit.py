import unittest
import numpy as np


class NativeLightGbmTests(unittest.TestCase):
    def test_lightgbm_roundtrip_with_real_native_training(self):
        import lightgbm as lgb
        x=np.tile(np.linspace(-1,1,400)[:,None],(1,8));y=x[:,0]
        params={'objective':'regression','verbosity':-1,'num_threads':1,'min_data_in_leaf':100,'num_leaves':3,'seed':1919}
        model=lgb.train(params,lgb.Dataset(x,label=y),num_boost_round=4)
        restored=lgb.Booster(model_str=model.model_to_string())
        np.testing.assert_allclose(model.predict(x),restored.predict(x),atol=0,rtol=0)
        self.assertGreater(np.std(model.predict(x)),0)

if __name__=='__main__':unittest.main()
