#!/usr/bin/env python3
"""Recompute closing-price diagnostics from hash-bound captures without rewriting any prices."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
from lot2_close_reference import primary_auction_closes, primary_exchange, calendar_days, read_auction_captures
from lot2_live_campaign import compare_prices


def audit(configuration, captures, campaign, output):
    start,end=configuration['Scope']['From'],configuration['Scope']['To']
    instruments=configuration['Instruments'];symbols=[row['Symbol'] for row in instruments]
    captures,campaign,output=Path(captures),Path(campaign),Path(output);output.mkdir(parents=True,exist_ok=True)
    auctions,receipts=read_auction_captures(captures,symbols,start,end)
    calendar_raw=(captures/'calendar-probe.json').read_bytes();calendar_receipt=json.loads((captures/'calendar-probe.receipt.json').read_text())
    if calendar_receipt['Status']!=200 or hashlib.sha256(calendar_raw).hexdigest()!=calendar_receipt['Sha256'] or calendar_receipt['Parameters']!={'start':start,'end':end} or calendar_receipt['Endpoint']!='https://paper-api.alpaca.markets/v2/calendar':
        raise ValueError('Calendar capture provenance mismatch')
    days=calendar_days(json.loads(calendar_raw),start,end);sessions={d['Date'] for d in days if d['CloseUtc'] is not None}
    (output/'provider-calendar-days.json').write_text(json.dumps(days,indent=2)+'\n')
    policy=configuration['ReconciliationPolicy'];absolute,relative=policy['AbsoluteTolerance'],policy['RelativeTolerance'];results=[]
    codes=configuration.get('PrimaryVenueCodeSets',{'ARCX':['P'],'XNYS':['N'],'XNGS':['Q'],'XNMS':['Q']})
    venue_reference=configuration.get('PrimaryVenueCodeReference')
    if venue_reference:
        reference_file=(captures/venue_reference['File']).resolve()
        if not reference_file.is_relative_to(captures.resolve()) or hashlib.sha256(reference_file.read_bytes()).hexdigest()!=venue_reference['Sha256']:
            raise ValueError('Venue identity source hash mismatch')
    for instrument in instruments:
        symbol=instrument['Symbol'];p=json.loads((campaign/'normalized'/('TwelveData-'+symbol+'.json')).read_text())['Rows'];r=json.loads((campaign/'normalized'/('Alpaca-'+symbol+'.json')).read_text())['Rows']
        original=compare_prices(p,r,absolute,relative);original_conflicts={x['Session']:x for x in original['Discrepancies']};references=[];ambiguous=[]
        auction_by_day={}
        for row in auctions[symbol]:
            day=row['d']
            if not start<=day<=end:continue
            if day in auction_by_day:raise ValueError('Duplicate auction day across pages')
            auction_by_day[day]=row
            venue=primary_exchange(instrument,day)
            try:references+=primary_auction_closes([row],codes[venue],start,end)
            except ValueError as error:ambiguous.append({'Session':day,'Reason':str(error),'Prints':row.get('c')})
        comparison=compare_prices([x for x in p if x['Session'] in sessions],references,absolute,relative)
        refs={x['Session']:x for x in references};mismatch={x['Session'] for x in comparison['Discrepancies']};classified=[]
        for day,conflict in sorted(original_conflicts.items()):
            status='MissingOrAmbiguousPrimaryAuction'
            if day in refs:
                status='PrimaryAuctionDisagreesWithTwelveData' if day in mismatch else 'PrimaryAuctionSupportsTwelveData'
                if status=='PrimaryAuctionSupportsTwelveData':
                    alternate=[x for x in auction_by_day[day].get('c') or [] if x['x'] not in refs[day]['AcceptedVenueCodes'] and abs(x['p']-conflict['ReferenceClose'])<=absolute+relative*abs(conflict['ReferenceClose'])]
                    if alternate:status='DifferentClosingVenuePrints'
            classified.append({'Session':day,'Classification':status,'OriginalComparison':conflict,'PrimaryAuction':refs.get(day),'ClosingPrints':auction_by_day.get(day,{}).get('c')})
        off_calendar=[{'Provider':provider,'Session':row['Session'],'Observation':row} for provider,rows in [('TwelveData',p),('Alpaca',r)] for row in rows if row['Session'] not in sessions]
        result={'Symbol':symbol,'InstrumentId':instrument['InstrumentId'],'DeclaredPrimaryExchange':instrument['Exchange'],'PrimaryVenueTransitions':instrument.get('PrimaryVenueTransitions',[]),
                'OriginalConflicts':len(original_conflicts),'Classifications':dict(Counter(x['Classification'] for x in classified)),'Findings':classified,'UnambiguousPrimaryAuctions':len(references),'AmbiguousPrimaryAuctions':ambiguous,
                'OffCalendarAuctionRows':[row for day,row in auction_by_day.items() if day not in sessions],'FullSeriesAuctionDiscrepancies':comparison['Discrepancies'],'MissingPrimaryAuctionSessions':comparison['OnlyPrimary'],'OffCalendar':off_calendar,
                'MissingProviderSessions':{provider:sorted(sessions-{x['Session'] for x in rows}) for provider,rows in [('TwelveData',p),('Alpaca',r)]}}
        results.append(result)
    reference_crosschecks=[]
    repository=Path(__file__).resolve().parents[1]
    for record in configuration['CalendarReferences']:
        raw=(repository/record['Path']).read_bytes()
        if hashlib.sha256(raw).hexdigest()!=record['Sha256']:raise ValueError('Retained calendar source hash mismatch')
        expected=json.loads(raw);actual={x['Date']:x for x in days};overlap=[x for x in expected['Days'] if start<=x['Date']<=end]
        differences=[x['Date'] for x in overlap if (x['OpenUtc'],x['CloseUtc'])!=(actual[x['Date']]['OpenUtc'],actual[x['Date']]['CloseUtc'])]
        reference_crosschecks.append({'Reference':record['Path'],'ComparedDates':len(overlap),'DifferentDates':differences})
    totals=Counter()
    for row in results:totals.update(row['Classifications'])
    report={'Scope':configuration['Scope'],'ReleaseEligible':False,'VenueIdentityReference':venue_reference,'SourceCaptureReceipts':receipts,'CalendarReceipt':calendar_receipt,'ExpectedProviderSessions':len(sessions),'OriginalConflicts':sum(x['OriginalConflicts'] for x in results),
            'Classifications':dict(totals),'Symbols':results,'CalendarCrosschecks':reference_crosschecks,
            'Limits':['Auction prices are a distinct convention, not a blanket replacement for daily bars','Participant identity normalization does not establish tape-code conformance or financial quote authority','Current metadata is not complete historical listing/lifetime proof','Provider calendar is a scoped crosscheck; original exchange authority and capture/publication qualification remain required','No adjudication approval, price replacement, or full release certificate is produced']}
    (output/'close-reference-audit.json').write_text(json.dumps(report,indent=2)+'\n')
    return report


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--configuration',type=Path,default=Path(__file__).resolve().parents[1]/'docs/certification/LOT2_PROVIDERS.json');parser.add_argument('--captures',type=Path,required=True);parser.add_argument('--campaign',type=Path,required=True);parser.add_argument('--output',type=Path,required=True);args=parser.parse_args()
    report=audit(json.loads(args.configuration.read_text()),args.captures,args.campaign,args.output)
    print(json.dumps({key:report[key] for key in ['ExpectedProviderSessions','OriginalConflicts','Classifications','CalendarCrosschecks','ReleaseEligible']}))
    return 2


if __name__=='__main__':raise SystemExit(main())
