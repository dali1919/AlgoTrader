"""Retain source-bound SEC calculation networks and XBRL instances; never fabricate debt."""
import argparse
import concurrent.futures
import datetime as dt
import hashlib
import http.client
import json
from pathlib import Path
import re
import threading
import time
import urllib.error
import urllib.request
import xml.etree.ElementTree as ET


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def calculation_name(raw, cik, accession):
    directory = json.loads(raw)['directory']
    if directory['name'].rstrip('/') != '/Archives/edgar/data/' + cik + '/' + accession:
        raise ValueError('Filing index identity mismatch')
    names = [row['name'] for row in directory['item'] if row['name'].lower().endswith(('_cal.xml', '-cal.xml'))]
    if not names:
        names = [row['name'] for row in directory['item'] if row['name'].lower().endswith('.xsd')]
    if len(names) != 1 or not local_name(names[0]):
        raise ValueError('One unambiguous local calculation linkbase is required')
    return names[0]


def local_name(name):
    return bool(name) and Path(name).name == name and not any(part in name for part in ['/', '\\', '..', '%'])


def instance_name(raw, calculation):
    names = [row['name'] for row in json.loads(raw)['directory']['item'] if row['name'].lower().endswith('.xml')]
    extracted = [name for name in names if name.lower().endswith('_htm.xml')]
    stem = re.sub(r'[_-]cal\.xml$', '', calculation, flags=re.I)
    stem = re.sub(r'\.xsd$', '', stem, flags=re.I)
    direct = [name for name in names if name == stem + '.xml']
    candidates = extracted or direct or [name for name in names
        if name.lower() != 'filingsummary.xml' and not re.fullmatch(r'R\d+\.xml', name, flags=re.I)
        and not name.lower().endswith(('_cal.xml', '_pre.xml', '_lab.xml', '_def.xml', '-cal.xml', '-pre.xml', '-lab.xml', '-def.xml'))]
    if len(candidates) != 1 or not local_name(candidates[0]):
        raise ValueError('One unambiguous local XBRL instance is required')
    return candidates[0]


class CaptureClient:
    def __init__(self, requests_per_second=8, inline_html=False):
        if not 0 < requests_per_second <= 8:
            raise ValueError('SEC collection is capped at eight requests per second')
        self.inline_html = inline_html
        self.interval = 1 / requests_per_second
        self.lock = threading.Lock()
        self.next_request = 0.0
        self.local = threading.local()

    def get(self, url):
        for attempt in range(2):
            with self.lock:
                delay = self.next_request - time.monotonic()
                if delay > 0:
                    time.sleep(delay)
                self.next_request = time.monotonic() + self.interval
            try:
                request = urllib.request.Request(url, headers={'User-Agent': 'AlgoTrader academic research'})
                with urllib.request.urlopen(request, timeout=45) as response:
                    raw = response.read(64_000_001)
                if len(raw) > 64_000_000:
                    raise ValueError('Source document exceeds the native reader limit')
                return raw, dt.datetime.now(dt.timezone.utc).isoformat()
            except urllib.error.HTTPError as error:
                if attempt == 0 and error.code in [429, 500, 502, 503, 504]:
                    time.sleep(2)
                    continue
                raise
            except (urllib.error.URLError, TimeoutError, http.client.HTTPException):
                if attempt:
                    raise
                time.sleep(1)
        raise RuntimeError('No response')


def retain(directory, prefix, raw, extension):
    name = prefix + '-' + digest(raw)[:20] + extension
    path = directory / name
    if path.exists():
        if path.read_bytes() != raw:
            raise ValueError('Immutable capture collision')
    else:
        path.write_bytes(raw)
        if path.read_bytes() != raw:
            raise OSError('Retained source bytes differ after write')
    return name


def capture_inline(directory, capture, client, index_raw=None, cik=None):
    """Supplement a capture without fetching its calculation or instance again."""
    try:
        raw = index_raw if index_raw is not None else (directory / capture['indexPath']).read_bytes()
        if digest(raw) != capture['indexSha256']:
            raise ValueError('Retained filing index changed')
        directory_name = json.loads(raw)['directory']['name'].rstrip('/')
        compact = capture['accession'].replace('-', '')
        if not re.fullmatch(r'/Archives/edgar/data/[0-9]+/' + re.escape(compact), directory_name):
            raise ValueError('Inline filing index identity mismatch')
        indexed_cik = directory_name.split('/')[-2]
        base = 'https://www.sec.gov' + directory_name + '/'
        calculation = calculation_name(raw, indexed_cik, compact)
        if (capture['indexUrl'] != base + 'index.json' or capture['url'] != base + calculation
                or cik is not None and int(indexed_cik) != int(cik)):
            raise ValueError('Inline URLs must belong to the exact SEC issuer and filing')
        names = [row['name'] for row in json.loads(raw)['directory']['item']]
        instance = instance_name(raw, calculation)
        stem = re.sub(r'_htm\.xml$', '', instance, flags=re.I)
        stem = re.sub(r'\.xml$', '', stem, flags=re.I)
        candidates = [name for name in names if name in [stem + '.htm', stem + '.html']]
        if len(candidates) != 1 or not local_name(candidates[0]):
            raise ValueError('One exact index-listed primary HTML document is required')
        url = capture['indexUrl'].rsplit('/', 1)[0] + '/' + candidates[0]
        html, observed = client.get(url)
        capture.update(htmlStatus='Captured', htmlPath=retain(directory, capture['accession'].replace('-', '') + '-inline', html, '.htm'),
                       htmlSha256=digest(html), htmlObservedAt=observed, htmlUrl=url)
    except (OSError, ValueError, KeyError, http.client.HTTPException) as error:
        capture.update(htmlStatus='Blocked', htmlReason=type(error).__name__ + ': ' + str(error))
    return capture


def collect_capture(directory, cik, accession, client):
    if not re.fullmatch(r'[0-9]{10}-[0-9]{2}-[0-9]{6}', accession):
        raise ValueError('Invalid accession')
    compact = accession.replace('-', '')
    base = 'https://www.sec.gov/Archives/edgar/data/' + str(int(cik)) + '/' + compact + '/'
    result = {'accession': accession, 'status': 'Blocked', 'indexUrl': base + 'index.json'}
    try:
        raw, observed = client.get(result['indexUrl'])
        result.update(indexPath=retain(directory, compact + '-index', raw, '.json'), indexSha256=digest(raw), indexObservedAt=observed)
        name = calculation_name(raw, str(int(cik)), compact)
        result['url'] = base + name
        xml, observed = client.get(result['url'])
        if name.lower().endswith('.xsd'):
            document = ET.fromstring(xml)
            if (document.tag != '{http://www.w3.org/2001/XMLSchema}schema'
                    or not document.findall('.//{http://www.xbrl.org/2003/linkbase}calculationLink')):
                raise ValueError('The filing schema must contain explicit embedded calculation networks')
        result.update(status='Captured', path=retain(directory, compact + '-cal', xml, '.xml'), sha256=digest(xml), observedAt=observed)
        try:
            result['instanceUrl'] = base + instance_name(raw, name)
            xml, observed = client.get(result['instanceUrl'])
            result.update(instanceStatus='Captured', instancePath=retain(directory, compact + '-instance', xml, '.xml'),
                          instanceSha256=digest(xml), instanceObservedAt=observed)
        except (OSError, ValueError, KeyError, http.client.HTTPException) as error:
            result.update(instanceStatus='Blocked', instanceReason=type(error).__name__ + ': ' + str(error))
    except (OSError, ValueError, KeyError, http.client.HTTPException, ET.ParseError) as error:
        result.update(reason=type(error).__name__ + ': ' + str(error))
    if result['status'] == 'Captured' and getattr(client, 'inline_html', False):
        capture_inline(directory, result, client, cik=cik)
    return result


def accessions_for(source):
    if not re.fullmatch(r'[A-Z][A-Z0-9.-]{0,14}', source['symbol']) or not re.fullmatch(r'[0-9]{10}', source['cik']):
        raise ValueError('Explicit symbol and ten-digit ASCII CIK are required')
    raw = Path(source['path']).read_bytes()
    if digest(raw).lower() != source['sha256'].lower():
        raise ValueError('CompanyFacts checksum mismatch')
    data = json.loads(raw)
    if str(data['cik']).zfill(10) != source['cik']:
        raise ValueError('CompanyFacts issuer mismatch')
    return sorted({row['accn'] for row in data['facts']['us-gaap']['Assets']['units']['USD']
                   if not row.get('start') and row['form'] in ['10-K', '10-K/A', '10-Q', '10-Q/A']})


def save_manifest(directory, source, captures):
    raw = (json.dumps({'cik': source['cik'], 'companyFactsSha256': source['sha256'],
                       'captures': [captures[key] for key in sorted(captures)]}, indent=2) + '\n').encode()
    snapshot = retain(directory, 'manifest', raw, '.json')
    temporary = directory / 'manifest.tmp'
    temporary.write_bytes(raw)
    temporary.replace(directory / 'manifest.json')
    return {**source, 'debtCalculationManifestPath': str((directory / snapshot).resolve()), 'debtCalculationManifestSha256': digest(raw)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('inputs', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--workers', type=int, default=8, choices=range(1, 9))
    parser.add_argument('--symbols', nargs='+')
    parser.add_argument('--inline-html', action='store_true', help='Retain exact primary HTML for bounded publisher-table qualification; default requests stay unchanged')
    args = parser.parse_args()
    sources = json.loads(args.inputs.read_text())
    if args.symbols:
        sources = [source for source in sources if source['symbol'] in args.symbols]
    sources.sort(key=lambda source: (source['symbol'] != 'GEHC', source['symbol']))
    args.output.mkdir(parents=True, exist_ok=True)
    client = CaptureClient(inline_html=args.inline_html)
    bound = []
    for source in sources:
        expected = accessions_for(source)
        directory = args.output / source['symbol']
        directory.mkdir(exist_ok=True)
        captures = {}
        previous = directory / 'manifest.json'
        if previous.exists():
            document = json.loads(previous.read_text())
            if document['cik'] != source['cik'] or document['companyFactsSha256'].lower() != source['sha256'].lower():
                raise ValueError('Prior collection belongs to another input')
            for capture in document['captures']:
                for field, hash_field in [('path', 'sha256'), ('indexPath', 'indexSha256'), ('instancePath', 'instanceSha256'), ('htmlPath', 'htmlSha256')]:
                    if field in capture:
                        if not local_name(capture[field]) or digest((directory / capture[field]).read_bytes()) != capture[hash_field]:
                            raise ValueError('Retained evidence changed')
                if args.inline_html and capture['status'] == 'Captured' and 'htmlStatus' not in capture:
                    capture_inline(directory, capture, client, cik=source['cik'])
                captures[capture['accession']] = capture
        with concurrent.futures.ThreadPoolExecutor(max_workers=args.workers) as pool:
            jobs = [pool.submit(collect_capture, directory, source['cik'], accession, client)
                    for accession in expected if accession not in captures]
            for future in concurrent.futures.as_completed(jobs):
                row = future.result()
                captures[row['accession']] = row
                save_manifest(directory, source, captures)
                if len(captures) % 20 == 0:
                    print(source['symbol'], len(captures), '/', len(expected), flush=True)
        bound.append(save_manifest(directory, source, captures))
        raw = (json.dumps(bound, indent=2) + '\n').encode()
        temporary = args.output / 'inputs.tmp'
        temporary.write_bytes(raw)
        temporary.replace(args.output / 'inputs-with-calculations.json')
        print(source['symbol'], 'complete;', len(captures), 'filings;', sum(row['status'] == 'Captured' for row in captures.values()), 'calculation captures', flush=True)


if __name__ == '__main__':
    main()

