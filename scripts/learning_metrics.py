"""Probability scores and exploratory paired date-block intervals."""
import math
import numpy as np


def scores(probabilities, label):
    p = np.asarray(probabilities, dtype=float)
    if p.ndim != 1 or len(p) < 2 or not np.isfinite(p).all() or (p < 0).any() or abs(p.sum() - 1) > 1e-6:
        raise ValueError('Invalid probability distribution')
    return (-math.log(max(1e-15, p[label])), float(((p - np.eye(len(p))[label]) ** 2).sum()),
            float(int(p.argmax()) == label))


def paired_interval(values, block, segments=None):
    values = np.asarray(values, dtype=float)
    result = {'mean': float(values.mean()), 'dates': len(values), 'block': block,
              'effective_blocks': len(values) // block, 'low': None, 'high': None}
    segments = [values] if segments is None else [np.asarray(segment) for segment in segments]
    if result['effective_blocks'] < 8 or any(len(segment) < 4 * block for segment in segments):
        return result
    rng = np.random.default_rng(781)
    sums = np.zeros(2000)
    for segment in segments:
        starts = rng.integers(0, len(segment), size=(2000, math.ceil(len(segment) / block), 1))
        indices = (starts + np.arange(block)) % len(segment)
        samples = segment[indices].reshape(2000, -1)[:, :len(segment)]
        sums += samples.sum(axis=1)
    bootstraps = sums / len(values)
    result['low'], result['high'] = map(float, np.quantile(bootstraps, [.025, .975]))
    return result
