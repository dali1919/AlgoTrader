#!/usr/bin/env python3
"""Current-snapshot corroboration for residual cases; never historical as-known or exchange-authority certification."""
import argparse
from datetime import datetime
from decimal import Decimal
import hashlib
import json
from pathlib import Path
from zoneinfo import ZoneInfo


def audit(minute_audit, snapshot_directory, issuer_directory, output):
    residual=json.loads(Path(minute_audit).read_text());root=Path(snapshot_directory);issuer=Path(issuer_directory)
    manifest=json.loads((root/'capture-manifest.json').read_text())['Files'];receipts=json.loads((root/'collection.json').read_text())['Results'];results=[]
    for case in residual['Cases']:
        if case['NumericallySupportsPrimary']:continue
        symbol,day=case['Symbol'],case['Session'];path=root/(symbol+'.json');raw=path.read_bytes();digest=hashlib.sha256(raw).hexdigest()
        receipt=next(x for x in receipts if x.get('Symbol')==symbol)
        if digest!=manifest[path.name]['Sha256'] or digest!=receipt['Sha256'] or receipt['HttpStatus']!=200:raise ValueError('Supplemental snapshot source hash mismatch')
        data=json.loads(raw)['chart']['result'][0]
        if data['meta']['symbol']!=symbol or data['meta']['currency']!='USD':raise ValueError('Supplemental snapshot identity/currency mismatch')
        zone=ZoneInfo(data['meta']['exchangeTimezoneName'])
        values=[value for at,value in zip(data['timestamp'],data['indicators']['quote'][0]['close']) if datetime.fromtimestamp(at,zone).date().isoformat()==day]
        if len(values)!=1 or values[0] is None or values[0]<=0:raise ValueError('Missing or ambiguous supplemental snapshot close')
        factor=Decimal(1);splits=[]
        for split in data.get('events',{}).get('splits',{}).values():
            effective=datetime.fromtimestamp(split['date'],zone).date().isoformat()
            if effective>day:
                numerator,denominator=Decimal(str(split['numerator'])),Decimal(str(split['denominator']))
                if not numerator.is_finite() or not denominator.is_finite() or min(numerator,denominator)<=0:raise ValueError('Invalid supplemental split ratio')
                factor*=numerator/denominator;splits.append({'EffectiveFrom':effective,**split})
        issuer_reference=None
        if splits:
            payload=(issuer/'apple-2020-split.html').read_bytes();issuer_reference=json.loads((issuer/'apple-2020-split.receipt.json').read_text())
            if symbol!='AAPL' or factor!=4 or len(splits)!=1 or splits[0]['EffectiveFrom']!='2020-08-31' or issuer_reference['Status']!=200 or hashlib.sha256(payload).hexdigest()!=issuer_reference['Sha256'] or b'four-for-one' not in payload or b'August 31, 2020' not in payload:
                raise ValueError('Supplemental split reconstruction lacks the specific issuer reference')
        reconstructed=Decimal(str(values[0]))*factor;primary=Decimal(str(case['OriginalComparison']['PrimaryClose']));allowance=Decimal(str(case['OriginalComparison']['Tolerance']))
        if not reconstructed.is_finite() or reconstructed<=0:raise ValueError('Invalid reconstructed supplemental close')
        results.append({'Symbol':symbol,'Session':day,'PrimaryClose':str(primary),'YahooQuotedClose':values[0],'SplitReconstructionFactor':str(factor),'ReconstructedHistoricalRawClose':str(reconstructed),
            'AppliedSplits':splits,'NumericallyCorroborated':abs(reconstructed-primary)<=allowance,'RawSourceSha256':digest,'Receipt':receipt,'IssuerReference':issuer_reference,
            'AsKnownAtHistoricalSession':False,'EligibleForDailySubstitution':False,'OriginalExchangeAuthority':False,'ReleaseEligible':False})
    report={'ReleaseEligible':False,'Scope':'Current-snapshot corroboration only. Future split factors are not historical as-known evidence. Original providers and daily observations are unchanged.',
            'AuctionCorroborations':residual['AuctionCorroborations'],'MinuteCorroborations':residual['SupplementalMinuteCorroborations'],'SupplementalSnapshotCorroborations':sum(x['NumericallyCorroborated'] for x in results),'Cases':results}
    Path(output).write_text(json.dumps(report,indent=2)+'\n');return report


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--minute-audit',type=Path,required=True);parser.add_argument('--snapshot-directory',type=Path,required=True);parser.add_argument('--issuer-directory',type=Path,required=True);parser.add_argument('--output',type=Path,required=True);args=parser.parse_args()
    report=audit(args.minute_audit,args.snapshot_directory,args.issuer_directory,args.output);print(json.dumps({k:v for k,v in report.items() if k not in ['Scope','Cases']}));return 2


if __name__=='__main__':raise SystemExit(main())
