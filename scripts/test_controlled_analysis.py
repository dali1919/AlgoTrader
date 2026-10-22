import unittest
from controlled_analysis import scores, paired_interval


class AnalysisTests(unittest.TestCase):
    def test_scores_perfect_and_uniform(self):
        self.assertEqual(scores([0., 1., 0.], 1), (0., 0., 1.))
        loss, brier, accuracy = scores([.5, .5], 1)
        self.assertAlmostEqual(loss, .6931471805599453)
        self.assertEqual(brier, .5)
        self.assertEqual(accuracy, 0.)

    def test_paired_constant_effect_and_small_sample(self):
        effect = paired_interval([-.02] * 100, 5)
        self.assertAlmostEqual(effect['low'], -.02)
        self.assertAlmostEqual(effect['high'], -.02)
        self.assertIsNone(paired_interval([-.02] * 10, 5)['low'])

    def test_scores_invalid_probability(self):
        for probabilities in ([.2, .3], [-.1, 1.1], [float('nan'), .5]):
            with self.assertRaises(ValueError):
                scores(probabilities, 1)

    def test_short_folds_do_not_create_false_interval_precision(self):
        segments = [[-.02] * 125 for _ in range(6)]
        self.assertIsNone(paired_interval(sum(segments, []), 63, segments)['low'])


if __name__ == '__main__':
    unittest.main()
