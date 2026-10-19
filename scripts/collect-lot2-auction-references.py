#!/usr/bin/env python3
"""Collect immutable SIP closing-auction/calendar references with bounded pagination and cache replay."""
import argparse
from datetime import date, datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
from certification_providers import http_get, load_credentials
from lot2_close_reference import read_auction_captures


def collect(configuration, directory, credentials, offline=False):
    directory=Path(directory);directory.mkdir(parents=True,exist_ok=True)
    headers={'APCA-API-KEY-ID':credentials.get('ALPACA_API_KEY_ID',''),'APCA-API-SECRET-KEY':credentials.get('ALPACA_API_SECRET_KEY','')}
    def capture(name,endpoint,parameters):
        path=directory/(name+'.json');receipt_path=directory/(name+'.receipt.json')
        if path.exists() and receipt_path.exists():
            raw=path.read_bytes();receipt=json.loads(receipt_path.read_text())
            if receipt['Endpoint']!=endpoint or receipt['Parameters']!=parameters or receipt['Status']!=200 or hashlib.sha256(raw).hexdigest()!=receipt['Sha256']:
                raise ValueError('Existing reference capture does not match its request/hash')
            return json.loads(raw)
        if offline:raise ValueError('Offline reference capture is absent')
        if not all(headers.values()):raise ValueError('Alpaca credentials are required')
        status,raw=http_get(endpoint,parameters,headers)
        if status!=200:raise ValueError('Reference HTTP status '+str(status))
        data=json.loads(raw)
        if not isinstance(data,(dict,list)) or isinstance(data,dict) and any(k in data for k in ['error','message','code']):raise ValueError('Invalid reference response')
        path.write_bytes(raw);receipt_path.write_text(json.dumps({'Endpoint':endpoint,'Parameters':dict(parameters),'CapturedAtUtc':datetime.now(timezone.utc).isoformat(),'Status':status,'Sha256':hashlib.sha256(raw).hexdigest()},indent=2)+'\n')
        return data
    start,end=configuration['Scope']['From'],configuration['Scope']['To'];symbols=[x['Symbol'] for x in configuration['Instruments']]
    parameters={'symbols':','.join(symbols),'start':start,'end':(date.fromisoformat(end)+timedelta(days=1)).isoformat(),'feed':'sip','limit':10000,'sort':'asc'}
    seen=set()
    for page in range(100):
        data=capture(f'auctions-{page}','https://data.alpaca.markets/v2/stocks/auctions',parameters)
        token=data.get('next_page_token')
        print(json.dumps({'Page':page,'More':bool(token)}),flush=True)
        if not token:break
        if token in seen:raise ValueError('Repeated reference pagination token')
        seen.add(token);parameters={**parameters,'page_token':token}
    else:raise ValueError('Reference pagination bound exceeded')
    read_auction_captures(directory,symbols,start,end)
    calendar=capture('calendar-probe','https://paper-api.alpaca.markets/v2/calendar',{'start':start,'end':end})
    if not isinstance(calendar,list) or not calendar:raise ValueError('US calendar response is absent')
    capture('exchanges','https://data.alpaca.markets/v2/stocks/meta/exchanges',{})


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--configuration',type=Path,default=Path(__file__).resolve().parents[1]/'docs/certification/LOT2_PROVIDERS.json');parser.add_argument('--secrets-file',type=Path);parser.add_argument('--output',type=Path,required=True);parser.add_argument('--offline',action='store_true');args=parser.parse_args()
    credentials=load_credentials(json.loads(args.secrets_file.read_text()) if args.secrets_file else {})
    collect(json.loads(args.configuration.read_text()),args.output,credentials,args.offline)
    return 0


if __name__=='__main__':raise SystemExit(main())
