"""Measure fundamental breadth and continuity; never infer model admission from coverage."""
import argparse
import collections
import datetime as dt
import hashlib
import json
import math
import statistics
from pathlib import Path

DEBT_POLICY = 'SEC-BalanceSheet-DisjointDebt-v2'
FEATURES = ['RevenueYoY', 'OperatingMargin', 'CfoToAssets', 'DebtToAssets',
            'Accruals', 'MarginChangeYoY', 'NetMargin', 'NetIncomeYoY', 'AssetsGrowthYoY']


def measure(rows, sessions):
    """Require a full interval partition emitted by the native qualification runner."""
    if not rows or type(sessions) is not int or sessions <= 0:
        raise ValueError('A nonempty complete session partition is required')
    end = complete = longest = run = potential = 0
    states = set()
    feature_sessions = [0] * len(FEATURES)
    for row in sorted(rows, key=lambda item: item['firstIndex']):
        first, last = row['firstIndex'], row['endExclusive']
        values = row['valuesAtStart']
        if (type(first) is not int or type(last) is not int or
                type(row['complete']) is not bool or first != end or
                last <= first or last > sessions or len(values) != 9):
            raise ValueError('Intervals must partition every session exactly once')
        if any(value is not None and
               (isinstance(value, bool) or not isinstance(value, (int, float)) or
                not math.isfinite(value)) for value in values):
            raise ValueError('Feature values must be finite numbers or explicit missing values')
        end = last
        for index, value in enumerate(values):
            if value is not None:
                feature_sessions[index] += last - first
        if row['complete']:
            proof = row.get('debtQualificationSha256')
            if (row.get('debtQualificationPolicy') != DEBT_POLICY or
                    not isinstance(proof, str) or len(proof) != 64 or
                    any(character not in '0123456789abcdefABCDEF' for character in proof) or
                    any(value is None for value in values)):
                raise ValueError('Complete rows need all factors and recognized debt evidence')
            complete += last - first
            run += last - first
            longest = max(longest, run)
            states.add(tuple(values))
        else:
            run = 0
            if values[3] is None and all(value is not None for i, value in enumerate(values) if i != 3):
                potential += last - first
    if end != sessions:
        raise ValueError('Incomplete session support')
    return {
        'featureSessions': feature_sessions,
        'completeSessions': complete,
        'longestCompleteRun': longest,
        'debtOnlyMissingSessions': potential,
        'distinctCompleteStates': len(states),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('intervals', type=Path)
    parser.add_argument('calendar', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    raw = args.intervals.read_bytes()
    calendar = args.calendar.read_bytes()
    dates = json.loads(calendar)
    session_dates = [row['session'] for row in dates]
    if not session_dates or session_dates != sorted(set(session_dates)):
        raise ValueError('A unique ordered session calendar is required')
    if any(dt.date.fromisoformat(date).isoformat() != date for date in session_dates):
        raise ValueError('Canonical ISO session dates are required')
    groups = collections.defaultdict(list)
    for line in raw.splitlines():
        row = json.loads(line)
        groups[row['symbol']].append(row)
    rows = [{'symbol': symbol, **measure(intervals, len(dates))}
            for symbol, intervals in groups.items()]
    if not rows:
        raise ValueError('No issuer intervals')
    for intervals in groups.values():
        for row in intervals:
            first, last = row['firstIndex'], row['endExclusive']
            if (row['firstSession'] != session_dates[first] or
                    row['throughSession'] != session_dates[last - 1] or
                    row['coveredSessions'] != last - first):
                raise ValueError('Interval dates do not match the supplied calendar')
    breadth = [0] * len(dates)
    for intervals in groups.values():
        for row in intervals:
            if row['complete']:
                for i in range(row['firstIndex'], row['endExclusive']):
                    breadth[i] += 1
    result = {
        'temporalMode': 'HistoricalReconstruction',
        'admission': 'Fundamental intervals only; price, security and label qualification are separate',
        'sourceSha256': hashlib.sha256(raw).hexdigest(),
        'calendarSha256': hashlib.sha256(calendar).hexdigest(),
        'firstSession': dates[0]['session'],
        'lastSession': dates[-1]['session'],
        'sessions': len(dates),
        'issuers': len(rows),
        'featureOrder': FEATURES,
        'featureSessions': [sum(row['featureSessions'][i] for row in rows) for i in range(len(FEATURES))],
        'breadth': {'minimum': min(breadth), 'median': statistics.median(breadth), 'last': breadth[-1]},
        'priority': sorted(rows, key=lambda row: (-row['debtOnlyMissingSessions'], row['symbol'])),
        'warning': ('Recovery opportunities are upper bounds, not recovered or admitted observations. '
                    'Distinct states are not statistically independent samples. '
                    'Input hashes and markers identify runner outputs; they do not independently verify raw filings.'),
    }
    with args.output.open('x') as output:
        json.dump(result, output, indent=2)
        output.write('\n')


if __name__ == '__main__':
    main()
