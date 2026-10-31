"""Calendar alignment is not security identity or economic-return certification."""
import math
from collections import Counter

def qualify_rows(rows, expected):
    expected = list(expected)
    if not expected:
        return dict(status='CalendarRequired',excluded=[],missing=[])
    expected_set = set(expected)
    if len(expected_set) != len(expected):
        raise ValueError('Expected calendar must contain unique sessions')
    dates = [r['datetime'] for r in rows]
    duplicates = sorted(d for d,n in Counter(dates).items() if n > 1)
    excluded = sorted(set(dates)-expected_set)
    missing = sorted(expected_set-set(dates))
    invalid = []
    for r in rows:
        if r['datetime'] not in expected_set:
            continue
        try:
            o,h,l,c,v = [float(r[k]) for k in ['open','high','low','close','volume']]
            if not all(math.isfinite(x) for x in [o,h,l,c,v]) or min(o,h,l,c)<=0 or v<0 or l>min(o,c) or h<max(o,c) or l>h:
                invalid.append(r['datetime'])
        except (KeyError,ValueError,TypeError):
            invalid.append(r['datetime'])
    status = 'DuplicateSessions' if duplicates else 'InvalidOhlcv' if invalid else 'MissingSessions' if missing else 'Complete'
    return dict(status=status,excluded=excluded,missing=missing,duplicates=duplicates,invalid=invalid)
