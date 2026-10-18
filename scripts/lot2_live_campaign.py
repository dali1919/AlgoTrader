"""Execute a bounded raw-price campaign; comparisons are not a full release certificate."""
from datetime import date, datetime, timedelta, timezone
from pathlib import Path
from zoneinfo import ZoneInfo
import argparse
import hashlib
import json
import math
import sys
import time
from certification_providers import build_plan, http_get, load_credentials
from lot2_close_reference import close_conventions_comparable


def compact_requests(requests):
    grouped = {}
    for row in requests:
        key = row['Provider'], row['Symbol']
        if key not in grouped: grouped[key] = dict(row)
        else:
            grouped[key]['From'] = min(grouped[key]['From'], row['From'])
            grouped[key]['To'] = max(grouped[key]['To'], row['To'])
    for row in grouped.values():
        if row['Provider'] == 'TwelveData' and (date.fromisoformat(row['To'])-date.fromisoformat(row['From'])).days + 1 > 5000:
            raise ValueError('Coalesced Twelve Data request could exceed its daily row cap')
    return list(grouped.values())


def _normalize(rows, start, end):
    result, sessions = [], set()
    for row in rows:
        if not start <= row['Session'] <= end: continue
        if row['Session'] in sessions: raise ValueError('Duplicate provider session')
        sessions.add(row['Session'])
        values = [row[key] for key in ('Open','High','Low','Close')]
        if not all(math.isfinite(value) and value > 0 for value in values): raise ValueError('Invalid OHLC')
        if not row['Low'] <= min(row['Open'],row['Close']) <= max(row['Open'],row['Close']) <= row['High']: raise ValueError('Invalid OHLC bounds')
        if not math.isfinite(row['Volume']) or row['Volume'] < 0: raise ValueError('Invalid volume')
        result.append(row)
    return sorted(result,key=lambda row:row['Session'])


def normalize_twelve(data, start, end):
    if 'values' not in data or data.get('status') == 'error': raise ValueError('Twelve Data did not return a price series')
    return _normalize([{'Session':row['datetime'][:10], **{target:float(row[source]) for source,target in
        [('open','Open'),('high','High'),('low','Low'),('close','Close'),('volume','Volume')]}} for row in data['values']],start,end)


def normalize_alpaca(data, start, end):
    return _normalize([{'Session':datetime.fromisoformat(row['t'].replace('Z','+00:00')).astimezone(ZoneInfo('America/New_York')).date().isoformat(),
        **{target:float(row[source]) for source,target in [('o','Open'),('h','High'),('l','Low'),('c','Close'),('v','Volume')]}} for row in data],start,end)


def compare_prices(primary, reference, absolute_tolerance, relative_tolerance):
    first={row['Session']:row['Close'] for row in primary}; second={row['Session']:row['Close'] for row in reference}
    discrepancies=[];maximum=0
    for session in sorted(first.keys() & second.keys()):
        difference=abs(first[session]-second[session]);tolerance=absolute_tolerance+relative_tolerance*abs(first[session]);maximum=max(maximum,difference)
        roundoff=4*sys.float_info.epsilon*max(1,abs(first[session]),abs(second[session])) if tolerance>0 else 0
        if difference>tolerance+roundoff:discrepancies.append({'Session':session,'PrimaryClose':first[session],'ReferenceClose':second[session],'Difference':difference,'Tolerance':tolerance})
    missing=sorted(first.keys()-second.keys());extra=sorted(second.keys()-first.keys())
    return {'Accepted':bool(first) and bool(second) and not discrepancies and not missing and not extra,
            'PrimarySessions':len(first),'ReferenceSessions':len(second),'CommonSessions':len(first.keys() & second.keys()),
            'OnlyPrimary':missing,'OnlyReference':extra,'MaximumAbsoluteDifference':maximum,'Discrepancies':discrepancies,
            'AbsoluteTolerance':absolute_tolerance,'RelativeTolerance':relative_tolerance,
            'Scope':'Pairwise raw close comparison; independent exchange-calendar completeness is not inferred'}


def partition_calendar(rows, days):
    accepted, findings = [], []
    for row in rows:
        day = days.get(row['Session'])
        if day is not None and day.get('CloseUtc') is None:
            findings.append({'Reason':'ClosedReferenceSession','Session':row['Session'],'Observation':row,'CalendarReference':day})
        else:
            accepted.append(row)
    return accepted, findings


def partition_pairs(primary, reference, absolute, relative):
    comparison = compare_prices(primary, reference, absolute, relative)
    first = {row['Session']:row for row in primary}; second = {row['Session']:row for row in reference}
    conflicts = {row['Session']:row for row in comparison['Discrepancies']}
    accepted, findings = [], []
    for session in sorted(first.keys() | second.keys()):
        observations = {provider:rows[session] for provider,rows in [('TwelveData',first),('Alpaca',second)] if session in rows}
        if len(observations) < 2 or session in conflicts:
            finding = {'Session':session,'Reason':'MissingIndependentProvider' if len(observations)<2 else 'ProviderCloseDiscrepancy','Observations':observations}
            if session in conflicts: finding['Comparison'] = conflicts[session]
            finding['Id'] = hashlib.sha256(json.dumps(finding,sort_keys=True,separators=(',',':')).encode()).hexdigest()
            findings.append(finding)
        else:
            accepted.append({'Session':session,'Observations':observations})
    return accepted, findings


def read_calendar_references(configuration):
    root = Path(__file__).resolve().parents[1]
    knowledge, receipts = {}, []
    for record in configuration.get('CalendarReferences',[]):
        path = (root/record['Path']).resolve()
        if not path.is_relative_to(root): raise ValueError('Calendar reference escapes repository')
        raw = path.read_bytes();digest = hashlib.sha256(raw).hexdigest()
        if digest != record['Sha256']: raise ValueError('Calendar reference hash mismatch')
        snapshot = json.loads(raw)
        for symbol in record['Symbols']:
            days = knowledge.setdefault(symbol,{})
            for day in snapshot['Days']:
                if day['Date'] in days and days[day['Date']]['CloseUtc'] != day['CloseUtc']:
                    raise ValueError('Conflicting calendar knowledge')
                days[day['Date']] = {**day,'ReferenceId':snapshot['Id'],'ReferenceSha256':digest}
        receipts.append(record)
    return knowledge, receipts


class CaptureClient:
    def __init__(self, directory, credentials, offline=False):
        self.directory=Path(directory);self.directory.mkdir(parents=True,exist_ok=True);self.credentials=credentials;self.captures=[];self.offline=offline

    def get(self, name, endpoint, params, headers=None):
        path=self.directory/(name+'.json');receipt=self.directory/(name+'.receipt.json')
        public={k:v for k,v in params.items() if k not in ('apikey','api_key')}
        specification={'Endpoint':endpoint,'Parameters':public}
        if path.is_file() and receipt.is_file():
            record=json.loads(receipt.read_text());content=path.read_bytes()
            if record['Request']!=specification or hashlib.sha256(content).hexdigest()!=record['Sha256']:raise ValueError('Cached capture mismatch')
        else:
            if self.offline: raise ValueError('Offline replay requires a retained capture and receipt')
            status,content=http_get(endpoint,params,headers or {})
            if status!=200:raise ValueError('HTTP status '+str(status))
            for secret in self.credentials.values():
                if secret:content=content.replace(secret.encode(),b'[REDACTED]')
            data=json.loads(content)
            if not isinstance(data,dict) or data.get('status')=='error' or any(key in data for key in ('Information','Note','error','error_message')):
                raise ValueError('Provider rejected request; code '+str(data.get('code') if isinstance(data,dict) else 'shape'))
            path.write_bytes(content);record={'Request':specification,'CapturedAtUtc':datetime.now(timezone.utc).isoformat(),'Sha256':hashlib.sha256(content).hexdigest(),'File':path.name};receipt.write_text(json.dumps(record,indent=2)+'\n')
        self.captures.append(record)
        return json.loads(content)


def run(configuration, credentials, output, offline=False):
    plan=build_plan(configuration); compact_requests(plan['Requests'])
    output=Path(output);output.mkdir(parents=True,exist_ok=True);client=CaptureClient(output/'captures',credentials,offline=offline)
    start,end=plan['Scope']['From'],plan['Scope']['To'];following=(date.fromisoformat(end)+timedelta(days=1)).isoformat()
    instruments=plan['Instruments'];symbols=[row['Symbol'] for row in instruments];series={};failures=[]
    for offset in range(0,len(symbols),8):
        if offset and not offline:
            print('Waiting for next Twelve Data quota window',flush=True)
            for _ in range(3):time.sleep(20)
            time.sleep(1)
        batch=symbols[offset:offset+8]
        try:
            data=client.get('TwelveData-'+str(offset),'https://api.twelvedata.com/time_series',{'symbol':','.join(batch),'interval':'1day','start_date':start,'end_date':following,'outputsize':5000,'adjust':'none','apikey':credentials['TWELVEDATA_API_KEY']})
            for symbol in batch:
                try:series[('TwelveData',symbol)]=normalize_twelve(data.get(symbol,data if len(batch)==1 else {}),start,end)
                except (ValueError,KeyError,TypeError) as error:failures.append({'Provider':'TwelveData','Symbol':symbol,'ErrorType':type(error).__name__})
        except (OSError,ValueError,KeyError) as error:failures.append({'Provider':'TwelveData','Symbols':batch,'ErrorType':type(error).__name__})
        print('Twelve Data batch completed:',','.join(batch),flush=True)
    token=None;seen=set();alpaca={symbol:[] for symbol in symbols};complete=False
    try:
        for page in range(100):
            params={'symbols':','.join(symbols),'timeframe':'1Day','start':start+'T00:00:00Z','end':following+'T00:00:00Z','limit':10000,'adjustment':'raw','feed':'sip','sort':'asc'}
            if token:params['page_token']=token
            data=client.get('Alpaca-'+str(page),'https://data.alpaca.markets/v2/stocks/bars',params,{'APCA-API-KEY-ID':credentials['ALPACA_API_KEY_ID'],'APCA-API-SECRET-KEY':credentials['ALPACA_API_SECRET_KEY']})
            if not isinstance(data.get('bars'),dict):raise ValueError('Missing Alpaca bars')
            for symbol,rows in data['bars'].items():
                if symbol not in alpaca:raise ValueError('Unknown Alpaca symbol')
                alpaca[symbol].extend(rows)
            print('Alpaca page completed:',page,flush=True);token=data.get('next_page_token')
            if not token:complete=True;break
            if token in seen:raise ValueError('Repeated pagination token')
            seen.add(token)
        if not complete:raise ValueError('Incomplete Alpaca pagination')
        for symbol,rows in alpaca.items():series[('Alpaca',symbol)]=normalize_alpaca(rows,start,end)
    except (OSError,ValueError,KeyError,TypeError) as error:failures.append({'Provider':'Alpaca','ErrorType':type(error).__name__})
    normalized=output/'normalized';normalized.mkdir(exist_ok=True);comparisons=[]
    candidate_directory=output/'candidates';candidate_directory.mkdir(exist_ok=True)
    calendar_knowledge,calendar_receipts=read_calendar_references(configuration)
    quarantine=[];candidate_rows=0
    policy=plan['ReconciliationPolicy']
    conventions={'TwelveData':'ExchangeEndOfDay','Alpaca':'ConsolidatedDaily'}
    definitions_comparable=close_conventions_comparable(list(conventions.values()),policy.get('RequireKnownCloseConvention',False))
    for instrument in instruments:
        symbol=instrument['Symbol']
        for provider in ('TwelveData','Alpaca'):
            rows=series.get((provider,symbol),[])
            (normalized/(provider+'-'+symbol+'.json')).write_text(json.dumps({'InstrumentId':instrument['InstrumentId'],'Provider':provider,'Currency':'USD','Adjustment':'Raw','BarSize':'1d','Rows':rows},separators=(',',':'))+'\n')
        eligible={}
        for provider in ('TwelveData','Alpaca'):
            accepted,rejected=partition_calendar(series.get((provider,symbol),[]),calendar_knowledge.get(symbol,{}))
            eligible[provider]=accepted
            quarantine.extend({'Symbol':symbol,'Provider':provider,**row} for row in rejected)
        comparison=compare_prices(eligible['TwelveData'],eligible['Alpaca'],policy['AbsoluteTolerance'],policy['RelativeTolerance'])
        comparisons.append({'InstrumentId':instrument['InstrumentId'],'Symbol':symbol,**comparison})
        candidates,findings=partition_pairs(eligible['TwelveData'],eligible['Alpaca'],policy['AbsoluteTolerance'],policy['RelativeTolerance'])
        quarantine.extend({'Symbol':symbol,**row} for row in findings)
        candidate_rows+=len(candidates)*2
        (candidate_directory/(symbol+'.json')).write_text(json.dumps({'InstrumentId':instrument['InstrumentId'],'ReleaseEligible':False,'Rows':candidates},separators=(',',':'))+'\n')
    report={'Scope':plan['Scope'],'ScopeLimits':plan['ScopeLimits'],'CapturedAtUtc':datetime.now(timezone.utc).isoformat(),'Comparisons':comparisons,'CollectionFailures':failures,
            'Captures':client.captures,'CalendarReferences':calendar_receipts,'CalendarCoverageComplete':False,'QuarantineFindings':len(quarantine),'CandidateObservations':candidate_rows,'Policy':policy,'CloseConventions':conventions,'CloseDefinitionsComparable':definitions_comparable,'TotalNormalizedRows':sum(len(rows) for rows in series.values()),'AllPairwiseComparisonsAccepted':definitions_comparable and not failures and not quarantine and all(row['Accepted'] for row in comparisons),
            'ToleranceRationale':'Existing production allowance: USD 0.01 plus one basis point of primary close, with four machine-epsilon price-scale roundoff only; original parameters are unchanged',
            'ReleaseEligible':False,'UnqualifiedEvidence':['Independent full-window calendars and lifecycle/universe references','Complete corporate-action/return and historical factor-vintage evidence','Full operational recovery and incident qualification']}
    report['NormalizedHashes']={p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in normalized.glob('*.json')}
    (output/'quarantine.json').write_text(json.dumps({'ReleaseEligible':False,'Findings':quarantine},indent=2)+'\n')
    (output/'campaign.json').write_text(json.dumps(report,indent=2)+'\n')
    print(json.dumps({'Rows':report['TotalNormalizedRows'],'ComparisonsAccepted':report['AllPairwiseComparisonsAccepted'],'Failures':failures,'Discrepancies':{x['Symbol']:len(x['Discrepancies']) for x in comparisons},'ReleaseEligible':False}),flush=True)
    return report


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--configuration',type=Path,default=Path(__file__).resolve().parents[1]/'docs/certification/LOT2_PROVIDERS.json');parser.add_argument('--secrets-file',type=Path,required=True);parser.add_argument('--output',type=Path,required=True);parser.add_argument('--offline',action='store_true',help='Replay only retained captures; no network calls or quota waits');args=parser.parse_args()
    report=run(json.loads(args.configuration.read_text()),load_credentials(json.loads(args.secrets_file.read_text())),args.output,offline=args.offline)
    return 0 if report['AllPairwiseComparisonsAccepted'] else 2


if __name__=='__main__':raise SystemExit(main())
