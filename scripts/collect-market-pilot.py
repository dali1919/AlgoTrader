"""Collect authenticated primary OHLC for a frozen roster without admitting prices."""
import argparse
import datetime as dt
import hashlib
import json
import math
import os
from pathlib import Path
import time
import urllib.error
import urllib.parse
import urllib.request


def digest(raw):
    return hashlib.sha256(raw).hexdigest()


def public_parameters(parameters):
    return {k:v for k,v in parameters.items() if k.lower() not in ['apikey','api_key','secret','token']}


def request_bounds(first, last):
    lower, upper = dt.date.fromisoformat(first), dt.date.fromisoformat(last)
    if lower > upper:
        raise ValueError('Ordered request dates required')
    return lower.isoformat(), (upper + dt.timedelta(days=1)).isoformat()


def retain(directory, raw, secrets):
    if any(value and value.encode() in raw for value in secrets):
        raise ValueError('Credential echo rejected before retention')
    path = directory / (digest(raw) + '.json')
    if path.exists():
        if path.read_bytes() != raw:
            raise ValueError('Immutable source collision')
    else:
        with path.open('xb') as stream:
            stream.write(raw)
    return path


def verify_receipt(receipt):
    raw = Path(receipt['path']).read_bytes()
    if digest(raw) != receipt['sha256']:
        raise ValueError('Retained response changed')
    return raw


def validate_page(document, symbol, first, last, maximum_rows=5000):
    if document.get('status') != 'ok':
        raise ValueError('Provider did not return a successful page')
    meta = document['meta']
    expected = {'symbol':symbol,'currency':'USD','interval':'1day','type':'Common Stock','exchange_timezone':'America/New_York'}
    if any(meta.get(k)!=v for k,v in expected.items()):
        raise ValueError('Primary instrument, type, currency, interval or timezone mismatch')
    rows = document['values']
    if not rows or len(rows) >= maximum_rows:
        raise ValueError('Empty or potentially truncated response')
    dates = []
    for row in rows:
        day = dt.date.fromisoformat(row['datetime']).isoformat()
        if not first <= day <= last:
            raise ValueError('Response exceeds frozen request window')
        values = []
        for field in ['open','high','low','close']:
            value = row[field]
            if isinstance(value, bool):
                raise ValueError('Boolean price')
            number = float(value)
            if not math.isfinite(number) or number <= 0:
                raise ValueError('Finite positive price required')
            values.append(number)
        opening, high, low, close = values
        if not low <= min(opening,close) <= max(opening,close) <= high:
            raise ValueError('Incoherent OHLC')
        dates.append(day)
    if len(dates)!=len(set(dates)) or dates not in [sorted(dates),sorted(dates,reverse=True)]:
        raise ValueError('Duplicate or unordered sessions')
    return len(rows)


def save(path, value):
    temporary = path.with_suffix(path.suffix+'.tmp')
    temporary.write_text(json.dumps(value,indent=2,allow_nan=False)+'\n')
    temporary.replace(path)


def collect(protocol_path, output, credentials_file=None):
    raw_protocol = protocol_path.read_bytes()
    protocol = json.loads(raw_protocol)
    roster = protocol['roster']
    if len(roster)!=100 or len({r['symbol'] for r in roster})!=100:
        raise ValueError('The frozen 100-issuer roster is required')
    private = json.loads(credentials_file.read_text()) if credentials_file else {}
    key = os.environ.get('TWELVEDATA_API_KEY') or private.get('twelvedata')
    if not key:
        raise ValueError('TWELVEDATA_API_KEY is not configured')
    secrets = list(private.values()) + [key]
    output.mkdir(parents=True,exist_ok=True)
    binding = {'protocolSha256':digest(raw_protocol),'collectorSha256':digest(Path(__file__).read_bytes())}
    if (output/'binding.json').exists() and json.loads((output/'binding.json').read_text())!=binding:
        raise ValueError('Resume belongs to another protocol or collector')
    save(output/'binding.json',binding)
    receipt_path = output/'receipts.json'
    receipts = json.loads(receipt_path.read_text()) if receipt_path.exists() else []
    existing = {(r['symbol'],r['from'],r['through']):r for r in receipts}
    if len(existing)!=len(receipts):
        raise ValueError('Duplicate acquisition receipt')
    for row in receipts:
        if 'path' in row:
            verify_receipt(row)
    last_request = 0.
    requests = len(receipts)
    for issuer in roster:
        symbol = issuer['symbol']
        directory = output/symbol
        directory.mkdir(exist_ok=True)
        for window in protocol['windows']:
            first,last = window['from'],window['through']
            if (symbol,first,last) in existing:
                continue
            start,end = request_bounds(first,last)
            public = {'symbol':symbol,'interval':'1day','start_date':start,'end_date':end,
                      'outputsize':5000,'adjust':protocol['adjustment'],'order':'asc','format':'JSON'}
            record = {'symbol':symbol,'cik':issuer['cik'],'from':first,'through':last,
                      'endpoint':'https://api.twelvedata.com/time_series','parameters':public,
                      'status':'Blocked','admitted':False}
            for attempt in range(2):
                if requests>=protocol['maximumHttpAttempts']:
                    raise ValueError('Registered request budget exhausted; retain partial acquisition')
                pause = protocol['minimumRequestSpacingSeconds']-(time.monotonic()-last_request)
                if pause>0:
                    time.sleep(pause)
                last_request = time.monotonic()
                requests += 1
                try:
                    query = urllib.parse.urlencode({**public,'apikey':key})
                    request = urllib.request.Request(record['endpoint']+'?'+query,headers={'User-Agent':'AlgoTrader-Research/1.0'})
                    try:
                        with urllib.request.urlopen(request,timeout=45) as response:
                            body = response.read(16_000_001)
                            status = response.status
                            headers = response.headers
                    except urllib.error.HTTPError as error:
                        body,status,headers = error.read(16_000_001),error.code,error.headers
                    if len(body)>16_000_000:
                        raise ValueError('Response size limit exceeded')
                    path = retain(directory,body,secrets)
                    record.update(path=str(path.resolve()),sha256=digest(body),bytes=len(body),httpStatus=status,
                                  observedAt=dt.datetime.now(dt.timezone.utc).isoformat(),attempt=attempt+1,
                                  creditsUsed=headers.get('api-credits-used'),creditsLeft=headers.get('api-credits-left'))
                    data = json.loads(body)
                    code = data.get('code',status)
                    if status==429 or code==429:
                        record['reason']='Provider quota rejected the request'
                        receipts.append(record);save(receipt_path,receipts)
                        raise RuntimeError('Provider quota gate reached; acquisition stopped without automatic repetition')
                    if status in [500,502,503,504] and attempt==0:
                        continue
                    record['providerCode']=data.get('code')
                    record['rows']=validate_page(data,symbol,first,last)
                    record['status']='RawPrimaryCapturedPendingQualification'
                    break
                except (OSError,ValueError,KeyError,TypeError) as error:
                    # Exceptions can include credential-bearing request URLs.
                    record['errorType']=type(error).__name__
                    if 'reason' not in record:
                        record['reason']='Source or OHLC validation failed; inspect retained nonsecret response'
                    break
            receipts.append(record)
            save(receipt_path,receipts)
            print(symbol,first,last,record['status'],record.get('rows',0),flush=True)
    expected={(r['symbol'],w['from'],w['through']) for r in roster for w in protocol['windows']}
    if {(r['symbol'],r['from'],r['through']) for r in receipts}!=expected:
        raise ValueError('Incomplete frozen acquisition inventory')
    save(output/'completion.json',{'registeredIssuers':100,'recordedWindows':len(receipts),
         'httpAttempts':requests,'newMarketAdmissions':0,'trainingPerformed':False})


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('protocol',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--credentials-file',type=Path,help='Optional private untracked file; never copied to outputs')
    args=parser.parse_args()
    collect(args.protocol,args.output,args.credentials_file)


if __name__=='__main__':main()
