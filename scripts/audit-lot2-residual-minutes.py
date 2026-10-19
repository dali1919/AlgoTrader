#!/usr/bin/env python3
"""Corroborate residual cases against final regular-session minutes; never substitute them for daily prices."""
import argparse
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
from certification_providers import http_get, load_credentials
from lot2_close_reference import assess_last_regular_minute, calendar_days


def audit_minutes(configuration, auction_audit, calendar_capture, minute_directory, output, credentials=None, collect=False):
    auction=json.loads(Path(auction_audit).read_text());raw_calendar=Path(calendar_capture).read_bytes()
    if hashlib.sha256(raw_calendar).hexdigest()!=auction['CalendarReceipt']['Sha256']:
        raise ValueError('Calendar capture hash mismatch')
    start,end=configuration['Scope']['From'],configuration['Scope']['To']
    if auction['Scope']!=configuration['Scope']:raise ValueError('Auction diagnostic scope differs from requested scope')
    calendar={x['Date']:x for x in calendar_days(json.loads(raw_calendar),start,end)}
    directory=Path(minute_directory);directory.mkdir(exist_ok=True,parents=True);credentials=credentials or {};results=[];seen=set()
    for instrument in auction['Symbols']:
        for finding in instrument['Findings']:
            if finding['Classification'] not in ['MissingOrAmbiguousPrimaryAuction','PrimaryAuctionDisagreesWithTwelveData']:continue
            symbol,day=instrument['Symbol'],finding['Session'];key=symbol,day
            if key in seen or not start<=day<=end:raise ValueError('Duplicate or out-of-scope residual case')
            seen.add(key)
            closing=calendar[day]['CloseUtc']
            if closing is None:raise ValueError('A closed exchange session has no final regular minute')
            at=datetime.fromisoformat(closing);parameters={'symbols':symbol,'start':(at-timedelta(minutes=1)).isoformat().replace('+00:00','Z'),
                'end':(at-timedelta(microseconds=1)).isoformat().replace('+00:00','Z'),'timeframe':'1Min','adjustment':'raw','feed':'sip','limit':10000}
            path=directory/(symbol+'-'+day+'.json');receipt_path=path.with_suffix('.receipt.json')
            endpoint='https://data.alpaca.markets/v2/stocks/bars'
            if not path.exists() or not receipt_path.exists():
                if not collect:raise ValueError('Residual minute capture is absent')
                headers={'APCA-API-KEY-ID':credentials.get('ALPACA_API_KEY_ID',''),'APCA-API-SECRET-KEY':credentials.get('ALPACA_API_SECRET_KEY','')}
                if not all(headers.values()):raise ValueError('Alpaca credentials are required')
                status,raw=http_get(endpoint,parameters,headers)
                if status!=200:raise ValueError('Minute reference HTTP status '+str(status))
                json.loads(raw);path.write_bytes(raw);receipt_path.write_text(json.dumps({'Endpoint':endpoint,'Parameters':parameters,'Status':status,'CapturedAtUtc':datetime.now(timezone.utc).isoformat(),'Sha256':hashlib.sha256(raw).hexdigest()},indent=2)+'\n')
            raw=path.read_bytes();receipt=json.loads(receipt_path.read_text())
            if receipt['Status']!=200 or receipt['Endpoint']!=endpoint or receipt['Parameters']!=parameters or receipt['Sha256']!=hashlib.sha256(raw).hexdigest():
                raise ValueError('Minute capture request or source hash mismatch')
            data=json.loads(raw)
            if not isinstance(data.get('bars'),dict) or set(data['bars'])-{symbol} or data.get('next_page_token'):
                raise ValueError('Unknown symbols or incomplete minute reference pagination')
            policy=configuration['ReconciliationPolicy'];primary=finding['OriginalComparison']['PrimaryClose']
            result=assess_last_regular_minute(data['bars'].get(symbol,[]),closing,primary,policy['AbsoluteTolerance'],policy['RelativeTolerance'])
            results.append({'Symbol':symbol,'Session':day,'OriginalComparison':finding['OriginalComparison'],'AuctionClassification':finding['Classification'],'Receipt':receipt,**result})
    supported=sum(x['NumericallySupportsPrimary'] for x in results)
    missing=[{'Symbol':x['Symbol'],'Session':x['Session']} for x in results if x['Status']=='MissingMinute']
    disagree=[{'Symbol':x['Symbol'],'Session':x['Session'],'PrimaryClose':x['OriginalComparison']['PrimaryClose'],'MinuteClose':x['ReferenceClose']} for x in results if x['Status']=='ObservedMinute' and not x['NumericallySupportsPrimary']]
    report={'ReleaseEligible':False,'OriginalDailyConflicts':auction['OriginalConflicts'],'AuctionCorroborations':sum(auction['Classifications'].get(k,0) for k in ['PrimaryAuctionSupportsTwelveData','DifferentClosingVenuePrints']),
        'SupplementalMinuteCorroborations':supported,'UncorroboratedCases':len(missing)+len(disagree),'MissingMinutes':missing,'DisagreeingMinutes':disagree,'Cases':results,
        'Scope':'Numerical corroboration only. Minute closes remain a distinct convention; daily replacement and certification are forbidden by this diagnostic.'}
    Path(output).write_text(json.dumps(report,indent=2)+'\n');return report


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--configuration',type=Path,default=Path(__file__).resolve().parents[1]/'docs/certification/LOT2_PROVIDERS.json');parser.add_argument('--auction-audit',type=Path,required=True);parser.add_argument('--calendar-capture',type=Path,required=True);parser.add_argument('--minute-directory',type=Path,required=True);parser.add_argument('--output',type=Path,required=True);parser.add_argument('--collect',action='store_true');parser.add_argument('--secrets-file',type=Path);args=parser.parse_args()
    credentials=load_credentials(json.loads(args.secrets_file.read_text()) if args.secrets_file else {})
    report=audit_minutes(json.loads(args.configuration.read_text()),args.auction_audit,args.calendar_capture,args.minute_directory,args.output,credentials,args.collect)
    print(json.dumps({k:v for k,v in report.items() if k not in ['Cases','Scope']}));return 2


if __name__=='__main__':raise SystemExit(main())
