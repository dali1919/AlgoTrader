"""Audit raw split-only primary/reference agreement without legal or model admission."""
import argparse
import datetime as dt
import hashlib
import json
import math
from pathlib import Path
from zoneinfo import ZoneInfo

FIELDS=['open','high','low','close']


def select_reference(fresh,prior,capture_day):
    if fresh.get('status')=='RawReferenceCandidate':
        return fresh
    if prior.get('status')=='RawReferenceCandidate' and prior.get('observedAt','')[:10]==capture_day:
        return prior
    return fresh


def coherent(values):
    if not all(isinstance(x,(int,float)) and not isinstance(x,bool) and math.isfinite(x) and x>0 for x in values):
        return False
    opening,high,low,close=values
    return low<=min(opening,close)<=max(opening,close)<=high


def compare(primary,reference):
    return coherent(primary) and coherent(reference) and all(abs(x-y)<=.01+.0001*abs(x) for x,y in zip(primary,reference))


def identity_status(symbol,cik,current):
    if symbol not in current:
        return 'NoCurrentTickerIdentity; historical review required'
    return 'CurrentTickerMatchesOnly; historical review required' if current[symbol]==cik else 'CurrentTickerBelongsToDifferentIssuer'


def runs(calendar,accepted,off_calendar):
    result=[];prior=None
    for day in calendar:
        if day not in accepted:
            prior=None
            continue
        if prior is None or any(prior<x<day for x in off_calendar):
            result.append([])
        result[-1].append(day);prior=day
    return result


def verified(record):
    raw=Path(record['path']).read_bytes()
    if hashlib.sha256(raw).hexdigest()!=record['sha256']:
        raise ValueError('Retained market capture changed')
    return json.loads(raw)


def audit(root,calendar_path,tickers_path,output,allow_incomplete=False,reference_receipts=None):
    protocol=json.loads((root/'protocol.json').read_text())
    roster=protocol['roster'];calendar=[r['session'] for r in json.loads(calendar_path.read_text())]
    if calendar!=sorted(set(calendar)) or not calendar:
        raise ValueError('Ordered unique exchange calendar required')
    first,last=calendar[0],calendar[-1];calset=set(calendar)
    if hashlib.sha256(calendar_path.read_bytes()).hexdigest()!=protocol['calendarSha256']:
        raise ValueError('Decision calendar differs from registration')
    primaries=json.loads((root/'primary/receipts.json').read_text())
    reference_path=reference_receipts or root/'market-availability/receipts.json'
    references={r['symbol']:r for r in json.loads(reference_path.read_text())}
    if len(references)!=100:
        raise ValueError('Reference inventory does not reconcile with roster')
    if not allow_incomplete and len(primaries)!=len(roster)*len(protocol['windows']):
        raise ValueError('Incomplete primary inventory')
    current={r['ticker']:str(r['cik_str']).zfill(10) for r in json.loads(tickers_path.read_text()).values()}
    details=[];zone=ZoneInfo('America/New_York')
    for issuer in roster:
        symbol=issuer['symbol'];primary={};errors=[];bad_primary=[];noncash=[]
        pages=[r for r in primaries if r['symbol']==symbol]
        for record in pages:
            if not record.get('path'):
                errors.append('Primary response not retained');continue
            document=verified(record)
            meta=document.get('meta',{})
            if document.get('status')!='ok' or any(meta.get(k)!=v for k,v in {'symbol':symbol,'currency':'USD','interval':'1day','type':'Common Stock','exchange_timezone':'America/New_York'}.items()):
                errors.append('Primary response or metadata rejected');continue
            if len(document.get('values',[]))>=5000:
                raise ValueError('Potentially truncated primary page')
            for row in document['values']:
                day=dt.date.fromisoformat(row['datetime']).isoformat()
                if not record['from']<=day<=record['through'] or day in primary:
                    raise ValueError('Primary date rebinding or duplicate session')
                try:values=[float(row[f]) if not isinstance(row[f],bool) else None for f in FIELDS]
                except (ValueError,TypeError):values=[None]*4
                primary[day]=values
                if not coherent(values):bad_primary.append(day)
        reference={};ref=references[symbol]
        if ref.get('path'):
            document=verified(ref);chart=document.get('chart',{});results=chart.get('result') or []
            if len(results)==1:
                result=results[0];meta=result['meta']
                if meta.get('symbol')==symbol and meta.get('currency')=='USD' and meta.get('exchangeTimezoneName')=='America/New_York' and meta.get('dataGranularity')=='1d':
                    quote=result['indicators']['quote'][0];timestamps=result.get('timestamp',[])
                    if any(len(quote[f])!=len(timestamps) for f in FIELDS):raise ValueError('Reference array mismatch')
                    for i,timestamp in enumerate(timestamps):
                        day=dt.datetime.fromtimestamp(timestamp,zone).date().isoformat()
                        if not first<=day<=last:continue
                        if day in reference:raise ValueError('Duplicate reference session')
                        reference[day]=[quote[f][i] for f in FIELDS]
                    for kind,events in result.get('events',{}).items():
                        if kind!='dividends':
                            for event in events.values():
                                day=dt.datetime.fromtimestamp(event['date'],zone).date().isoformat()
                                noncash.append({'kind':kind,'session':day,'event':event})
                else:errors.append('Reference metadata rejected')
            else:errors.append('Reference unavailable')
        accepted={d for d in calset&primary.keys()&reference.keys() if compare(primary[d],reference[d])}
        mismatch=sorted(d for d in calset&primary.keys()&reference.keys() if d not in accepted)
        off=(set(primary)|set(reference))-calset
        windows=runs(calendar,accepted,off)
        details.append({'symbol':symbol,'cik':issuer['cik'],'origin':issuer['origin'],
            'identityStatus':identity_status(symbol,issuer['cik'],current),'primaryPages':len(pages),
            'primarySessions':len(calset&primary.keys()),'referenceSessions':len(calset&reference.keys()),
            'corroboratedOhlcSessions':len(accepted),'mismatchSessions':mismatch,'badPrimaryOhlcSessions':bad_primary,
            'offCalendarSessions':sorted(off),'sourceErrors':errors,'noncashEvents':noncash,
            'corroboratedWindows':[{'from':w[0],'through':w[-1],'sessions':len(w)} for w in windows],
            'longestCorroboratedRun':max(map(len,windows),default=0),'marketAdmission':'NotEstablishedByNumericalAudit'})
    result={'status':'PartialNumericalAudit' if allow_incomplete else 'NumericalAuditComplete',
            'registeredIssuers':100,'primaryWindows':len(primaries),'referenceIssuers':len(references),
            'referenceReceiptsSha256':hashlib.sha256(reference_path.read_bytes()).hexdigest(),
            'from':first,'through':last,'priceBasis':'SplitAdjustedOHLCNoDividends','volumeQualified':False,
            'tolerance':{'absolute':.01,'relative':.0001},'assets':details,
            'totalCorroboratedIssuerSessions':sum(r['corroboratedOhlcSessions'] for r in details),
            'issuersWith220SessionRun':sum(r['longestCorroboratedRun']>=220 for r in details),
            'newMarketAdmissions':0,'modelFits':0,
            'limits':['Numerical comparison does not qualify historical issuer/security continuity or every corporate event',
                      'Malformed, off-calendar and discrepant observations remain recorded; no price imputation',
                      'A blocked whole-page capture may contain individually corroborated subwindows; native admission must reparse the exact scoped raw sources']}
    with output.open('x') as f:json.dump(result,f,indent=2,allow_nan=False);f.write('\n')
    print(json.dumps({k:v for k,v in result.items() if k not in ['assets','limits']},indent=2))


def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('root',type=Path);p.add_argument('calendar',type=Path)
    p.add_argument('tickers',type=Path);p.add_argument('output',type=Path);p.add_argument('--allow-incomplete',action='store_true')
    p.add_argument('--reference-receipts',type=Path,help='Explicit hash-recorded reference inventory; never selected by numerical agreement')
    a=p.parse_args();audit(a.root,a.calendar,a.tickers,a.output,a.allow_incomplete,a.reference_receipts)


if __name__=='__main__':main()
