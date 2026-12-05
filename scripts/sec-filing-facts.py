"""Create an explicitly derived SEC source from hash-bound, consolidated XBRL facts."""
import argparse
import copy
import datetime as dt
from decimal import Decimal, InvalidOperation
import hashlib
import io
import json
from pathlib import Path
import re
from urllib.parse import unquote, urlsplit
import xml.etree.ElementTree as ET

INSTANCE = '{http://www.xbrl.org/2003/instance}'
XSI = '{http://www.w3.org/2001/XMLSchema-instance}'


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def verified(path, expected):
    raw = Path(path).read_bytes()
    if digest(raw).lower() != expected.lower():
        raise ValueError('Source hash mismatch')
    return raw


def validate_reference(cik, accession, instance_url, metadata_url):
    if not re.fullmatch(r'\d{10}', cik) or not re.fullmatch(r'\d{10}-\d{2}-\d{6}', accession):
        raise ValueError('Stable SEC issuer and accession required')
    prefix = '/Archives/edgar/data/' + str(int(cik)) + '/' + accession.replace('-', '') + '/'
    uri = urlsplit(instance_url)
    suffix = unquote(uri.path[len(prefix):]) if uri.path.startswith(prefix) else ''
    if (uri.scheme != 'https' or uri.netloc != 'www.sec.gov' or uri.query or uri.fragment
            or not suffix or '/' in suffix or '\\' in suffix or not suffix.lower().endswith('.xml')
            or metadata_url != 'https://data.sec.gov/submissions/CIK' + cik + '.json'):
        raise ValueError('Exact SEC issuer/filing instance and publication metadata required')


def extract(raw, cik):
    if b'<!DOCTYPE' in raw.upper() or b'<!ENTITY' in raw.upper():
        raise ValueError('DTD/entity declarations are prohibited')
    root = ET.fromstring(raw)
    if root.tag != INSTANCE + 'xbrl':
        raise ValueError('An extracted XBRL instance is required')
    contexts, units = {}, set()
    namespaces, conflicting_prefixes = {}, set()
    for _, (prefix, namespace) in ET.iterparse(io.BytesIO(raw), events=['start-ns']):
        if prefix in namespaces and namespaces[prefix] != namespace:
            conflicting_prefixes.add(prefix)
        namespaces.setdefault(prefix, namespace)
    context_ids = set()
    for context in root.findall(INSTANCE + 'context'):
        if context.get('id') in context_ids:
            raise ValueError('Duplicate context ID')
        context_ids.add(context.get('id'))
        identity = context.find('.//' + INSTANCE + 'identifier')
        if (identity is None or identity.get('scheme') != 'http://www.sec.gov/CIK'
                or (identity.text or '').zfill(10) != cik or context.find('.//' + INSTANCE + 'segment') is not None
                or context.find('.//' + INSTANCE + 'scenario') is not None):
            continue
        period = context.find(INSTANCE + 'period')
        if period is None:
            continue
        children = list(period)
        if [x.tag for x in children] == [INSTANCE + 'instant']:
            start, end = None, children[0].text
        elif [x.tag for x in children] == [INSTANCE + 'startDate', INSTANCE + 'endDate']:
            start, end = children[0].text, children[1].text
        else:
            continue
        if start and dt.date.fromisoformat(start) > dt.date.fromisoformat(end):
            raise ValueError('Invalid source period')
        if context.get('id') in contexts:
            raise ValueError('Duplicate context ID')
        contexts[context.get('id')] = (start, end)
    unit_ids = set()
    for unit in root.findall(INSTANCE + 'unit'):
        if unit.get('id') in unit_ids:
            raise ValueError('Duplicate unit ID')
        unit_ids.add(unit.get('id'))
        measures = list(unit)
        if len(measures) == 1 and measures[0].tag == INSTANCE + 'measure' and (measures[0].text or '').split(':')[-1] == 'USD':
            # Resolve the QName prefix instead of accepting a lookalike currency namespace.
            prefix = (measures[0].text or '').split(':')[0]
            if prefix in conflicting_prefixes:
                raise ValueError('Ambiguous currency namespace')
            if namespaces.get(prefix) == 'http://www.xbrl.org/2003/iso4217':
                units.add(unit.get('id'))
    groups = {}
    for fact in root:
        if fact.get('contextRef') not in contexts or fact.get('unitRef') not in units:
            continue
        namespace, _, concept = fact.tag[1:].partition('}') if fact.tag.startswith('{') else ('', '', fact.tag)
        if not re.fullmatch(r'https?://fasb\.org/us-gaap/20\d\d', namespace):
            continue
        start, end = contexts[fact.get('contextRef')]
        dt.date.fromisoformat(end)
        key = (concept, start, end)
        if fact.get(XSI + 'nil') in ['true', '1']:
            groups.setdefault(key, []).append(None)
            continue
        try:
            value = Decimal((fact.text or '').strip())
        except InvalidOperation as error:
            raise ValueError('Invalid numeric monetary fact') from error
        if not value.is_finite():
            raise ValueError('Nonfinite monetary fact')
        decimals = fact.get('decimals')
        if decimals == 'INF':
            radius = Decimal(0)
        elif decimals and re.fullmatch(r'-?\d+', decimals) and abs(int(decimals)) <= 28:
            radius = Decimal(10) ** -int(decimals) / 2
        else:
            raise ValueError('Explicit supported numeric accuracy is required')
        groups.setdefault(key, []).append((value, radius, fact.get('contextRef')))
    result = []
    for (concept, start, end), values in groups.items():
        numeric = [v for v in values if v is not None]
        if not numeric:
            continue
        if len(numeric) != len(values):
            raise ValueError('Nil/numeric source conflict')
        if max(v - r for v, r, _ in numeric) > min(v + r for v, r, _ in numeric):
            raise ValueError('Inconsistent rounded source duplicates')
        precision = min(r for _, r, _ in numeric)
        best = [row for row in numeric if row[1] == precision]
        if len({v for v, _, _ in best}) != 1:
            raise ValueError('Equal-accuracy source conflict')
        value, _, context = best[-1]
        row = {'concept': concept, 'end': end, 'val': int(value) if value == value.to_integral_value() else float(value),
               'sourceContext': context, 'radius': str(precision)}
        if start is not None:
            row['start'] = start
        result.append(row)
    if not result:
        raise ValueError('No consolidated USD standard facts')
    return result


def augment(original, instance, metadata, cik, accession):
    if str(original.get('cik')).zfill(10) != cik or str(metadata.get('cik')).zfill(10) != cik:
        raise ValueError('Issuer mismatch')
    recent = metadata['filings']['recent']
    matches = [i for i, value in enumerate(recent['accessionNumber']) if value == accession]
    if len(matches) != 1 or recent['form'][matches[0]] not in ['10-Q', '10-K', '10-Q/A', '10-K/A']:
        raise ValueError('Exact public filing metadata is required')
    i = matches[0]
    filed = recent['filingDate'][i]
    dt.date.fromisoformat(filed)
    output = copy.deepcopy(original)
    changes = []
    for fact in extract(instance, cik):
        if fact['end'] > filed:
            raise ValueError('Source period exceeds publication date')
        concept = fact.pop('concept')
        context, radius = fact.pop('sourceContext'), Decimal(fact.pop('radius'))
        units = output['facts'].setdefault('us-gaap', {}).setdefault(concept, {'units': {}})['units'].setdefault('USD', [])
        existing = [r for r in units if r.get('start') == fact.get('start') and r['end'] == fact['end'] and r['accn'] == accession]
        if existing:
            if any(abs(Decimal(str(r['val'])) - Decimal(str(fact['val']))) > radius for r in existing):
                raise ValueError('API/instance source conflict')
            continue
        units.append({**fact, 'accn': accession, 'filed': filed, 'form': recent['form'][i]})
        changes.append({'concept': concept, **fact, 'sourceContext': context})
    output['_algoTraderDerived'] = {'kind': 'SEC-bound-filing-augmentation-v1', 'accession': accession,
                                    'canonicalOriginalSha256': digest(json.dumps(original, sort_keys=True).encode()),
                                    'instanceSha256': digest(instance), 'addedFacts': len(changes)}
    return output, changes


def bind_calculations(source, item, projected_hash, output):
    path = Path(source['debtCalculationManifestPath'])
    manifest = json.loads(verified(path, source['debtCalculationManifestSha256']))
    if manifest['cik'] != source['cik'] or manifest['companyFactsSha256'].lower() != source['sha256'].lower():
        raise ValueError('Original calculation manifest belongs to another source')
    directory = output / source['symbol']
    directory.mkdir()

    def retain(capture, origin):
        for field, hash_field in [('path', 'sha256'), ('indexPath', 'indexSha256'),
                                 ('instancePath', 'instanceSha256'), ('htmlPath', 'htmlSha256')]:
            if field not in capture:
                continue
            name = capture[field]
            if not name or Path(name).name != name or any(token in name for token in ['..', '/', '\\', '%']):
                raise ValueError('Calculation source must stay within its manifest directory')
            raw = verified(origin / name, capture[hash_field])
            destination = directory / name
            if destination.exists():
                if destination.read_bytes() != raw:
                    raise ValueError('Source collision')
            else:
                destination.write_bytes(raw)

    for capture in manifest['captures']:
        retain(capture, path.parent)
    supplement = item['capture']
    previous = [c for c in manifest['captures'] if c['accession'] == supplement['accession']]
    if previous and previous[0].get('status') == 'Captured':
        if any(previous[0].get(field) != supplement.get(field) for field in ['sha256', 'instanceSha256']):
            raise ValueError('Existing filing source cannot be silently replaced')
    else:
        retain(supplement, Path(item['directory']))
        manifest['captures'] = [c for c in manifest['captures'] if c['accession'] != supplement['accession']] + [supplement]
    manifest['captures'].sort(key=lambda c: c['accession'])
    manifest['companyFactsSha256'] = projected_hash
    target = directory / 'manifest.json'
    target.write_text(json.dumps(manifest, indent=2) + '\n')
    return str(target.resolve()), digest(target.read_bytes())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('inputs', type=Path)
    parser.add_argument('filings', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    args.output.mkdir(exist_ok=False)
    requested = json.loads(args.inputs.read_text())
    inputs = {r['symbol']: r for r in requested}
    if len(inputs) != len(requested):
        raise ValueError('Duplicate input issuer')
    items = json.loads(args.filings.read_text())
    if not items:
        raise ValueError('Nonempty supplemental filing request required')
    receipts, bound = [], []
    seen = set()
    for item in items:
        source = inputs[item['symbol']]
        if not re.fullmatch(r'[A-Z][A-Z0-9.-]{0,15}', source['symbol']) or source['symbol'] in seen:
            raise ValueError('One safe, unique supplemental filing per issuer is required')
        seen.add(source['symbol'])
        capture, directory = item['capture'], Path(item['directory'])
        if capture.get('instanceStatus') != 'Captured':
            raise ValueError('Complete instance capture required')
        instance_url = 'https://www.sec.gov/Archives/edgar/data/' + str(int(source['cik'])) + '/' + capture['accession'].replace('-', '') + '/'
        if not capture['instanceUrl'].startswith(instance_url) or Path(capture['instancePath']).name != capture['instancePath']:
            raise ValueError('Exact filing URL and local source path required')
        validate_reference(source['cik'], capture['accession'], capture['instanceUrl'], item['metadata']['url'])
        original = verified(source['path'], source['sha256'])
        metadata = verified(item['metadata']['path'], item['metadata']['sha256'])
        instance = verified(directory / capture['instancePath'], capture['instanceSha256'])
        output, changes = augment(json.loads(original), instance, json.loads(metadata), source['cik'], capture['accession'])
        output['_algoTraderDerived'].update(rawOriginalSha256=source['sha256'], metadataSha256=item['metadata']['sha256'])
        target = args.output / (source['symbol'] + '.derived.json')
        with target.open('x') as stream:
            stream.write(json.dumps(output, separators=(',', ':'), allow_nan=False) + '\n')
        record = {'symbol': source['symbol'], 'path': str(target.resolve()), 'sha256': digest(target.read_bytes()),
                  'observedAt': max(source['observedAt'], item['metadata']['observedAt'], capture['instanceObservedAt']),
                  'cik': source['cik'], 'addedFacts': changes, 'sourceKind': 'SEC-bound-filing-augmentation-v1'}
        manifest, manifest_hash = bind_calculations(source, item, record['sha256'], args.output)
        bound.append({key: record[key] for key in ['symbol', 'path', 'sha256', 'observedAt', 'cik', 'sourceKind']}
                     | {'debtCalculationManifestPath': manifest, 'debtCalculationManifestSha256': manifest_hash})
        receipts.append(record)
        (args.output / 'receipts.json').write_text(json.dumps(receipts, indent=2) + '\n')
        print(source['symbol'], len(changes), 'actual source facts recovered', flush=True)
    (args.output / 'inputs-with-proofs.json').write_text(json.dumps(bound, indent=2) + '\n')


if __name__ == '__main__':
    main()
