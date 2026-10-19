"""Independent primary-venue closing-auction references; original daily bars stay immutable."""
from datetime import date, datetime
import math
from zoneinfo import ZoneInfo


def primary_auction_closes(rows, exchange, start, end):
    codes=[exchange] if isinstance(exchange,str) else list(exchange) if isinstance(exchange,(list,tuple)) else []
    if not codes or len(codes)!=len(set(codes)) or any(not isinstance(code,str) or len(code)!=1 or not 'A'<=code<='Z' for code in codes):
        raise ValueError('Explicit unique primary venue codes are required')
    first,last=date.fromisoformat(start),date.fromisoformat(end)
    if first>last:raise ValueError('Invalid auction reference window')
    output=[];seen=set()
    for row in rows:
        session=date.fromisoformat(row['d'])
        if not first<=session<=last:continue
        if session in seen:raise ValueError('Duplicate auction session')
        seen.add(session)
        prints=[p for p in (row.get('c') or []) if p['x'] in codes]
        if not prints:continue
        for p in prints:
            timestamp=datetime.fromisoformat(p['t'].replace('Z','+00:00'))
            if not math.isfinite(p['p']) or p['p']<=0 or not math.isfinite(p['s']) or p['s']<=0 or p['c'] not in {'6','M'}:
                raise ValueError('Invalid primary closing print')
            if timestamp.tzinfo is None or timestamp.astimezone(ZoneInfo('America/New_York')).date()!=session:
                raise ValueError('Closing print timestamp does not match exchange session')
        if len({p['p'] for p in prints})!=1:raise ValueError('Conflicting primary closing prices require explicit adjudication')
        output.append({'Session':session.isoformat(),'Close':prints[0]['p'],'ExchangeCode':prints[0]['x'],'AcceptedVenueCodes':sorted(codes),
                       'Convention':'PrimaryExchangeAuction','Prints':prints})
    return sorted(output,key=lambda row:row['Session'])


def calendar_days(rows, start, end):
    from datetime import time, timedelta, timezone
    first,last=date.fromisoformat(start),date.fromisoformat(end)
    if first>last or (last-first).days>37000:raise ValueError('Invalid bounded calendar window')
    selected={}
    zone=ZoneInfo('America/New_York')
    for row in rows:
        day=date.fromisoformat(row['date'])
        if not first<=day<=last:raise ValueError('Calendar response escapes requested scope')
        if day in selected:raise ValueError('Duplicate calendar session')
        opened=datetime.combine(day,time.fromisoformat(row['open']),zone)
        closed=datetime.combine(day,time.fromisoformat(row['close']),zone)
        if opened>=closed:raise ValueError('Invalid regular-session hours')
        selected[day]={'Date':day.isoformat(),'OpenUtc':opened.astimezone(timezone.utc).isoformat(),
                       'CloseUtc':closed.astimezone(timezone.utc).isoformat(),'ClosureReason':None}
    if not selected:raise ValueError('Empty calendar response cannot prove a closed interval')
    return [selected.get(day,{'Date':day.isoformat(),'OpenUtc':None,'CloseUtc':None,'ClosureReason':'AbsentFromProviderCalendar'})
            for day in (first+timedelta(days=n) for n in range((last-first).days+1))]


def primary_exchange(instrument, session):
    day=date.fromisoformat(session)
    transitions=sorted(instrument.get('PrimaryVenueTransitions',[]),key=lambda x:x['EffectiveFrom'])
    previous=None
    for row in transitions:
        effective=date.fromisoformat(row['EffectiveFrom'])
        if not row['Source'] or row['Before']==row['After'] or previous is not None and (effective<=previous[0] or row['Before']!=previous[1]):
            raise ValueError('Ambiguous or unsupported primary venue history')
        previous=effective,row['After']
    if not transitions:return instrument['Exchange']
    if transitions[-1]['After']!=instrument['Exchange']:raise ValueError('Listing history disagrees with current metadata')
    selected=transitions[0]['Before']
    for row in transitions:
        if day>=date.fromisoformat(row['EffectiveFrom']):selected=row['After']
    return selected


def close_conventions_comparable(conventions, required):
    allowed={None,'ExchangeEndOfDay','ConsolidatedDaily','PrimaryExchangeAuction'}
    return bool(conventions) and len(set(conventions))==1 and all(x in allowed for x in conventions) and (not required or conventions[0] is not None)


def read_auction_captures(directory, symbols, start, end):
    from datetime import timedelta
    from pathlib import Path
    import hashlib, json, re
    directory=Path(directory)
    pages=sorted((p for p in directory.glob('auctions-*.json') if re.fullmatch(r'auctions-\d+\.json',p.name)),key=lambda p:int(p.stem.split('-')[1]))
    if not pages or len(pages)>100:raise ValueError('Missing or unbounded auction pages')
    expected={'symbols':','.join(symbols),'start':start,'end':(date.fromisoformat(end)+timedelta(days=1)).isoformat(),'feed':'sip','limit':10000,'sort':'asc'}
    result={symbol:[] for symbol in symbols};receipts=[];token=None;seen=set()
    for number,path in enumerate(pages):
        if path.name!=f'auctions-{number}.json':raise ValueError('Noncontiguous auction pages')
        receipt=json.loads(path.with_suffix('.receipt.json').read_text());raw=path.read_bytes()
        params={**expected,**({'page_token':token} if token else {})}
        if receipt['Status']!=200 or receipt['Endpoint']!='https://data.alpaca.markets/v2/stocks/auctions' or receipt['Parameters']!=params or hashlib.sha256(raw).hexdigest()!=receipt['Sha256']:
            raise ValueError('Auction capture provenance mismatch')
        document=json.loads(raw)
        if not isinstance(document.get('auctions'),dict):raise ValueError('Invalid auction response')
        for symbol,rows in document['auctions'].items():
            if symbol not in result:raise ValueError('Unexpected auction symbol')
            result[symbol].extend(rows)
        token=document.get('next_page_token');receipts.append(receipt)
        if not token and number!=len(pages)-1:raise ValueError('Unexpected pages after final auction response')
        if token in seen:raise ValueError('Repeated auction pagination token')
        if token:seen.add(token)
    if token:raise ValueError('Incomplete auction pagination')
    return result,receipts


def assess_last_regular_minute(rows, close_utc, primary_close, absolute, relative):
    from datetime import timedelta
    import sys
    closing=datetime.fromisoformat(close_utc.replace('Z','+00:00'))
    if closing.tzinfo is None or not all(math.isfinite(v) and v>=0 for v in [absolute,relative]) or not math.isfinite(primary_close) or primary_close<=0:
        raise ValueError('Invalid minute diagnostic policy or calendar close')
    result={'Convention':'ConsolidatedLastRegularMinuteClose','EligibleForDailySubstitution':False,'NumericallySupportsPrimary':False}
    if not rows:return {**result,'Status':'MissingMinute'}
    if len(rows)!=1:raise ValueError('Ambiguous final regular-session minute')
    row=rows[0];at=datetime.fromisoformat(row['t'].replace('Z','+00:00'))
    if at.tzinfo is None or at!=closing-timedelta(minutes=1):raise ValueError('Minute is not the final regular-session interval')
    if not all(math.isfinite(row[k]) and row[k]>0 for k in ['o','h','l','c','v']) or not row['l']<=min(row['o'],row['c'])<=max(row['o'],row['c'])<=row['h']:
        raise ValueError('Invalid final-minute OHLCV')
    allowance=absolute+relative*abs(primary_close);roundoff=4*sys.float_info.epsilon*max(1,abs(primary_close),abs(row['c'])) if allowance>0 else 0
    return {**result,'Status':'ObservedMinute','ReferenceClose':row['c'],'Difference':abs(primary_close-row['c']),'Tolerance':allowance,
            'NumericallySupportsPrimary':abs(primary_close-row['c'])<=allowance+roundoff,'Bar':row}
