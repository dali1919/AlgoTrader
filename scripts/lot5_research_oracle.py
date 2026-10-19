"""Independent Decimal recurrence for frozen research data; no production imports."""
from decimal import Decimal, localcontext
from datetime import datetime, timedelta
import hashlib
import json
from math import isfinite


def require(condition, message):
    if not condition:
        raise ValueError(message)


def fingerprint(rows):
    return hashlib.sha256(json.dumps(rows, separators=(',', ':'), sort_keys=True).encode()).hexdigest()


def verify_portable_archive(archive):
    envelope = json.loads(archive)
    payload = envelope['PayloadJson']
    require(hashlib.sha256(payload.encode()).hexdigest().upper() == envelope['Sha256'], 'Portable envelope changed')
    package = json.loads(payload)
    require(package['SchemaVersion'] == 1, 'Unsupported portable schema')
    context, dataset, catalog = package['Context'], package['Dataset'], package['Catalog']
    require(dataset['CatalogVersionId'] == catalog['Id']
            and dataset['InstrumentId'] in {row['Id'] for row in catalog['Instruments']}, 'Portable catalog identity changed')
    def instant(value):
        result = datetime.fromisoformat(value.replace('Z', '+00:00'))
        require(result.utcoffset() is not None, 'An explicit UTC offset is required')
        return result
    cutoff = instant(context['AsOfUtc'])
    expected = {(row['Family'], row['VersionId']): row for row in context['Inputs']}
    require(expected and len(expected) == len(context['Inputs']) == len(package['Sources']), 'Invalid source inventory')
    families = set()
    for source in package['Sources']:
        reference = source['Reference']
        key = reference['Family'], reference['VersionId']
        require(key in expected and expected.pop(key) == reference, 'Portable reference identity changed')
        require(hashlib.sha256(source['PayloadJson'].encode()).hexdigest().upper() == reference['ContentHash']
                and instant(reference['AvailableAtUtc']) <= cutoff, 'Portable source payload or eligibility changed')
        families.add(reference['Family'])
    observations = {}
    for row in dataset['Observations']:
        at = instant(row['AsOf'])
        key = row['EventId'], at
        require(key not in observations and instant(row['AvailableAt']) <= at <= cutoff
                and len(row['Values']) == len(dataset['FeatureSchema']['FeatureNames'])
                and all(isinstance(value, (int, float)) and not isinstance(value, bool) and isfinite(value)
                        for value in row['Values']), 'Invalid frozen feature observation')
        observations[key] = row
    require(observations, 'A portable dataset requires feature observations')
    labels = set()
    for row in dataset['Labels']:
        at = instant(row['AsOf'])
        key = row['EventId'], at
        require(key in observations and key not in labels
                and instant(row['AvailableAt']) >= instant(row['OutcomeKnownAt'])
                >= at + timedelta(days=dataset['OutcomeDefinition']['HorizonDays']), 'Invalid independent label maturity')
        labels.add(key)
    return {'Accepted': True, 'ArchiveSha256': hashlib.sha256(archive.encode()).hexdigest(),
            'FeaturePayloadSha256': fingerprint(dataset), 'SourceFamilies': sorted(families),
            'FeatureRows': len(observations), 'LabelRows': len(labels)}

def verify_series(corpus, actual, scope, windows):
    require(len(actual) == len(scope['Symbols']) and {row['Symbol'] for row in actual} == set(scope['Symbols'])
            and len({row['InstrumentId'] for row in actual}) == len(actual), 'Exact fixed basket required')
    require(windows and len({row['Id'] for row in windows}) == len(windows), 'Unique frozen windows required')
    reports, compared = [], 0
    with localcontext() as context:
        context.prec = 50
        for instrument in sorted(actual, key=lambda row: row['Symbol']):
            identity = instrument['InstrumentId']
            native = [row['Input'] for row in corpus['MarketRows'] if row['Input']['Provider'] == 'TwelveData'
                      and row['Input']['SourceInstrumentId'] == identity]
            prices = sorted([(row['TimestampUtc'][:10], Decimal(str(row['Close']))) for row in native])
            require(len(prices) >= 2 and len({day for day, _ in prices}) == len(prices), 'Invalid native inventory')
            observed_prices, observed = instrument['Prices'], instrument['Series']
            require(len(observed_prices) == len(prices) == len(observed), 'Missing production sessions')
            actions = {}
            for action in corpus['Actions']:
                if action['InstrumentId'] != identity:
                    continue
                day = action['ExSession']
                split, cash = Decimal(action['SplitRatio']), Decimal(action['CashPerOldShare'])
                require(day not in actions and day in {session for session, _ in prices[1:]}
                        and split.is_finite() and cash.is_finite() and split > 0 and cash >= 0, 'Invalid corporate action')
                actions[day] = split, cash
            split_wealth = gross_wealth = Decimal(100)
            rows = []
            previous = prices[0][1]
            for index, (day, close) in enumerate(prices):
                require(close.is_finite() and close > 0, 'Invalid reference close')
                require(observed_prices[index]['Session'] == observed[index]['Session'] == day
                        and Decimal(str(observed_prices[index]['RawClose'])) == close, 'Production raw input changed')
                if index:
                    split, cash = actions.get(day, (Decimal(1), Decimal(0)))
                    split_wealth *= split * close / previous
                    gross_wealth *= (split * close + cash) / previous
                for name, expected in (('SplitOnlyIndex', split_wealth), ('GrossReinvestmentIndex', gross_wealth)):
                    value = Decimal(str(observed[index][name]))
                    require(value.is_finite() and abs(value - expected) <= Decimal('0.00000001')
                            + Decimal('0.0000000001') * abs(expected), 'Independent wealth recurrence mismatch')
                    compared += 1
                # Fixed precision makes dataset identity portable across Decimal runtime rounding contexts.
                rows.append({'Session': day, 'RawClose': str(close.normalize()),
                             'SplitOnlyIndex': format(split_wealth, '.10f'),
                             'GrossReinvestmentIndex': format(gross_wealth, '.10f')})
                previous = close
            for window in windows:
                selected = [row for row in rows if window['From'] <= row['Session'] <= window['To']]
                require(selected, 'Frozen window has no retained coverage')
                reports.append({'Symbol': instrument['Symbol'], 'Window': window['Id'], 'Rows': len(selected),
                                'From': selected[0]['Session'], 'To': selected[-1]['Session'],
                                'DatasetSha256': fingerprint(selected)})
    return {'Accepted': True, 'ComparedSeriesPoints': compared, 'Windows': reports,
            'WindowManifestSha256': fingerprint(windows), 'FixedBasketSha256': fingerprint(sorted(scope['Symbols']))}
