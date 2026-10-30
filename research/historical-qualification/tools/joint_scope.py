"""Contiguous complete-data scopes are diagnostics, not inferred certificates."""
from collections import Counter

def frontier(rows, sessions):
    sessions = list(sessions)
    if not sessions or sessions != sorted(set(sessions)):
        raise ValueError('A unique ordered session calendar is required')
    symbols = sorted({r['symbol'] for r in rows})
    keys = [(r['symbol'], r['session']) for r in rows]
    if len(set(keys)) != len(keys) or set(keys) != {(s,d) for s in symbols for d in sessions}:
        raise ValueError('Exact unique symbol/session support is required')
    if any(type(r['complete']) is not bool for r in rows):
        raise ValueError('Completeness must be explicit Boolean evidence')
    lookup = {d:0 for d in sessions}
    positions = {s:i for i,s in enumerate(symbols)}
    for r in rows:
        if r['complete']:
            lookup[r['session']] |= 1 << positions[r['symbol']]
    masks = [lookup[d] for d in sessions]
    best = {}
    for start in range(len(sessions)):
        mask = (1 << len(symbols))-1
        for end in range(start,len(sessions)):
            mask &= masks[end]
            if not mask:
                break
            count = mask.bit_count()
            score = (end-start+1, sessions[end])
            if count not in best or score > best[count][0]:
                best[count] = (score, dict(symbols=[s for i,s in enumerate(symbols) if mask & (1<<i)],
                    start=sessions[start], through=sessions[end], sessions=end-start+1,
                    assetSessions=count*(end-start+1)))
    return [best[n][1] for n in sorted(best)]

def training_allowed(gates):
    required = ['prices','fundamentals','identity','events','chronology']
    return all(gates.get(name) is True for name in required)
