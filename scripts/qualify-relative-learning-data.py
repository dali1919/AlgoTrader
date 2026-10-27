"""Qualify a retained research panel; do not train or promote prediction models.

Stdlib only. Cash distributions are reinvested at ex-date close, excluding the
purchase ex-date. Vendor adjusted close is a diagnostic, not the target label.
"""
import argparse
import bisect
import collections
import csv
import datetime as dt
import functools
import hashlib
import json
import math
from pathlib import Path
from zoneinfo import ZoneInfo

FEATURES=('RevenueYoY','NetMargin','CfoToAssets','Accruals')
TAGS={'Revenue':['RevenueFromContractWithCustomerExcludingAssessedTax','SalesRevenueNet','Revenues','SalesRevenueGoodsNet','RegulatedAndUnregulatedOperatingRevenue'],
      'NetIncome':['NetIncomeLoss','ProfitLoss'],'Assets':['Assets'],
      'OperatingCashFlow':['NetCashProvidedByUsedInOperatingActivities'],
      'OperatingCashFlowContinuing':['NetCashProvidedByUsedInOperatingActivitiesContinuingOperations'],
      'OperatingCashFlowDiscontinued':['CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations']}

@functools.lru_cache(maxsize=65536)
def date(value):return dt.date.fromisoformat(value)

@functools.lru_cache(maxsize=65536)
def instant(value):return dt.datetime.fromisoformat(value.replace('Z','+00:00'))

def is_available(publication,decision):return instant(publication)<instant(decision)

def after_filing_day(filed):
    midnight=dt.datetime.combine(date(filed)+dt.timedelta(days=1),dt.time(),ZoneInfo('America/New_York'))
    return midnight.astimezone(dt.timezone.utc).isoformat()

def total_cashflow(values):
    if 'OperatingCashFlow' in values:return values['OperatingCashFlow']
    if {'OperatingCashFlowContinuing','OperatingCashFlowDiscontinued'}<=values.keys():
        return values['OperatingCashFlowContinuing']+values['OperatingCashFlowDiscontinued']
    return None

def cash_return(closes,opens,dividends,entry,exit_index):
    if not 0<=entry<=exit_index<len(closes):raise ValueError('Invalid return window')
    if any(not math.isfinite(d) or d<0 for d in dividends[entry:exit_index+1]):raise ValueError('Invalid cash distribution')
    if any(not math.isfinite(c) or c<=0 for c in closes[entry:exit_index+1]) or not math.isfinite(opens[entry]) or opens[entry]<=0:raise ValueError('Invalid price')
    wealth=closes[entry]/opens[entry]
    for i in range(entry+1,exit_index+1):wealth*=(closes[i]+dividends[i])/closes[i-1]
    return wealth-1

def expected_adjustment_jump(previous_close,dividend):
    if not math.isfinite(previous_close) or not math.isfinite(dividend) or previous_close<=0 or not 0<=dividend<previous_close:
        raise ValueError('Invalid vendor multiplier inputs')
    return previous_close/(previous_close-dividend)

def conventional_split(event):
    numerator=event['numerator'];denominator=event['denominator']
    # Large vendor pseudo-split ratios may encode noncash distributions.
    return all(isinstance(v,(int,float)) and not isinstance(v,bool)
               and math.isfinite(v) and int(v)==v and 1<=v<=10
               for v in (numerator,denominator))

def crosses_unexplained(indices,entry,exit_index):
    return bisect.bisect_right(indices,exit_index)>bisect.bisect_right(indices,entry)

def ttm(facts,concept,end):
    candidates=[f for f in facts if f['Concept']==concept and f['Unit']=='USD' and f['PeriodStart']]
    annual=[f for f in candidates if f['PeriodEnd']==end and 350<=(date(end)-date(f['PeriodStart'])).days<=380]
    if len(annual)==1:return annual[0]['Value']
    values=[];cursor=end
    for _ in range(4):
        matches=[f for f in candidates if f['PeriodEnd']==cursor and 75<=(date(cursor)-date(f['PeriodStart'])).days<=125]
        if len(matches)!=1:return None
        values.append(matches[0]['Value']);cursor=(date(matches[0]['PeriodStart'])-dt.timedelta(days=1)).isoformat()
    if not 350<=(date(end)-date(cursor)).days<=380:return None
    return sum(values)

def formula_values(snapshot):
    if snapshot['AgesDays'][0]>180:return dict.fromkeys(FEATURES)
    facts=snapshot['Dependencies'];end=(date(snapshot['DecisionAt'][:10])-dt.timedelta(days=snapshot['AgesDays'][0])).isoformat()
    current=ttm(facts,'Revenue',end)
    previous_ends=[f['PeriodEnd'] for f in facts if f['Concept']=='Revenue' and 350<=(date(end)-date(f['PeriodEnd'])).days<=380]
    previous=ttm(facts,'Revenue',max(previous_ends)) if previous_ends else None
    assets=[f for f in facts if f['Concept']=='Assets' and f['PeriodStart'] is None]
    current_assets=[f['Value'] for f in assets if f['PeriodEnd']==end]
    previous_assets=[f for f in assets if 350<=(date(end)-date(f['PeriodEnd'])).days<=380]
    mean_assets=(current_assets[0]+max(previous_assets,key=lambda f:f['PeriodEnd'])['Value'])/2 if current_assets and previous_assets else None
    income=ttm(facts,'NetIncome',end);cash=ttm(facts,'OperatingCashFlow',end)
    divide=lambda n,d:n/d if n is not None and d is not None and d>0 else None
    return {'RevenueYoY':current/previous-1 if current is not None and previous is not None and previous>0 else None,
            'NetMargin':divide(income,current),'CfoToAssets':divide(cash,mean_assets),
            'Accruals':divide(income-cash if income is not None and cash is not None else None,mean_assets)}

def stream_array(path):
    decoder=json.JSONDecoder()
    with Path(path).open() as source:
        buffer=source.read(1048576).lstrip()
        if not buffer.startswith('['):raise ValueError('Expected JSON array')
        buffer=buffer[1:];eof=False
        while True:
            buffer=buffer.lstrip(' \r\n\t,')
            if buffer.startswith(']'):return
            try:value,end=decoder.raw_decode(buffer)
            except json.JSONDecodeError:
                if eof:raise
                more=source.read(1048576);eof=not more;buffer+=more
            else:
                yield value;buffer=buffer[end:]

def sha(path):
    value=hashlib.sha256()
    with Path(path).open('rb') as source:
        for block in iter(lambda:source.read(1048576),b''):value.update(block)
    return value.hexdigest()

def verified_json(path,capture):
    if sha(path)!=capture['sha256']:raise ValueError('Capture hash mismatch: '+str(path))
    return json.loads(Path(path).read_text())

def raw_fact_index(document):
    selected={}
    for concept,tags in TAGS.items():
        for priority,tag in enumerate(tags):
            for row in document['facts']['us-gaap'].get(tag,{}).get('units',{}).get('USD',[]):
                if row.get('form') not in ('10-K','10-Q','10-K/A','10-Q/A'):continue
                key=(concept,row.get('start'),row['end'],row['accn'])
                candidate=(priority,row['val'],row['filed'])
                if key not in selected or priority<selected[key][0]:selected[key]=candidate
                elif priority==selected[key][0] and candidate!=selected[key]:raise ValueError('Ambiguous raw fact')
    result={key:(value,filed) for key,(_,value,filed) in selected.items()}
    groups=collections.defaultdict(dict)
    for (concept,start,end,version),(value,filed) in result.items():
        if concept.startswith('OperatingCashFlow'):groups[start,end,version][concept]=(value,filed)
    for (start,end,version),values in groups.items():
        if 'OperatingCashFlow' in values:continue
        if {'OperatingCashFlowContinuing','OperatingCashFlowDiscontinued'}<=values.keys():
            result['OperatingCashFlow',start,end,version]=(total_cashflow({key:value[0] for key,value in values.items()}),max(v[1] for v in values.values()))
    return result

def trace_dependency(fact,index,expected_issuer=None):
    if expected_issuer is not None and fact['Issuer']!=expected_issuer:return False
    concept,start,end,version=(fact[k] for k in ('Concept','PeriodStart','PeriodEnd','Version'))
    if version.startswith('difference:'):
        _,current_version,previous_version=version.split(':')
        previous_end=(date(start)-dt.timedelta(days=1)).isoformat()
        candidates=[]
        for (c,fiscal_start,e,v),(current,filed) in index.items():
            if (c,e,v)!=(concept,end,current_version):continue
            previous=index.get((concept,fiscal_start,previous_end,previous_version))
            if previous is not None:candidates.append((current-previous[0],max(filed,previous[1])))
        candidates=list(set(candidates))
        if len(candidates)!=1:return False
        value,filed=candidates[0]
    else:
        raw=index.get((concept,start,end,version))
        if raw is None:return False
        value,filed=raw
    return math.isclose(value,fact['Value'],rel_tol=1e-12,abs_tol=1e-6) and instant(after_filing_day(filed))==instant(fact['AvailableFrom'])

def write_json(path,value):path.write_text(json.dumps(value,indent=2,allow_nan=False)+'\n')

def write_csv(path,rows):
    with path.open('w',newline='') as source:
        writer=csv.DictWriter(source,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)

def qualify(data,snapshots,events,output,tolerance):
    output.mkdir(parents=True,exist_ok=False)
    series=json.loads((data/'series.json').read_text())
    universe=json.loads((data/'universe.json').read_text())
    issuers={i['symbol']:i for i in universe['issuers']}
    manifest=json.loads((data/'sources/manifest.json').read_text())
    for item in manifest:
        if sha(data/'sources'/item['path'])!=item['sha256']:raise ValueError('SEC source hash mismatch')
    captures=json.loads((events/'events-manifest.json').read_text())
    if len(captures)!=len(series) or any(c['status']!='Captured' for c in captures):raise ValueError('Complete event capture required')
    capture_by_symbol={c['symbol']:c for c in captures}
    input_hashes={'prices':sha(data/'series.json'),'features':sha(snapshots),'universe':sha(data/'universe.json'),'sourceManifest':sha(data/'sources/manifest.json'),
                  'eventManifest':sha(events/'events-manifest.json'),
                  'retainedPriceCaptures':{s['Symbol']:sha(data/'raw'/s['Symbol']/'chart.json') for s in series}}
    policy={'version':'relative-input-qualification-v1','scope':'Conditional retained-panel research, not economic validation',
            'adjustmentJumpLogTolerance':tolerance,'returnConvention':'Next open to decision+63 close; positive cash distributions reinvested at ex-date close; entry ex-date excluded',
            'rawDividendUnitConvention':'Vendor amounts are treated on the split-adjusted quote basis, tested against factor jumps; do not divide by splits again',
            'corporateActionAdmission':'Unreviewed vendor split numerator/denominator outside integer 1..10 is quarantined, including 252-session input lookback; this heuristic does not certify conventional splits',
            'availability':'Strict AvailableFrom < DecisionAt under inherited next-local-midnight filing-day convention',
            'inputs':input_hashes,'auditScriptSha256':sha(Path(__file__)),
            'recordedAt':dt.datetime.now(dt.timezone.utc).isoformat()}
    write_json(output/'policy.json',policy)
    target={'Version':'cash-reinvestment-research-v1','HorizonSessions':63,'Kind':'GrossCashDistributionReturn',
            'Entry':'NextSessionOpen','Exit':'DecisionPlus63SessionClose','Reinvestment':'ExDateCloseExcludingEntryExDate',
            'NoncashDistributions':'QuarantineUnreviewedVendorPseudoSplits','ClassificationDiagnosticCostBps':20}
    target_id=hashlib.sha256(json.dumps(target,sort_keys=True,separators=(',',':')).encode()).hexdigest()
    write_json(output/'target.json',{'id':target_id,'definition':target})
    audit=[];actions=[];monthly=[];price_profiles={};raw_indices={}
    anchor=next(s for s in series if s['Symbol']=='AAPL')
    month_ends={}
    for bar in anchor['Bars']:
        if '2006-01-01'<=bar['Session']<'2026-10-01':month_ends[bar['Session'][:7]]=bar['Session']
    dates=set(month_ends.values())
    for s in series:
        symbol=s['Symbol'];bars=s['Bars'];n=len(bars);sessions=[b['Session'] for b in bars];lookup={d:i for i,d in enumerate(sessions)}
        p=events/'events'/f'{symbol}.json'
        raw=verified_json(p,capture_by_symbol[symbol])['chart']['result'][0]
        if raw['meta']['symbol']!=symbol or raw['meta']['currency']!=s['Currency']:raise ValueError('Event capture identity/currency mismatch')
        quote=raw['indicators']['quote'][0];adj=raw['indicators']['adjclose'][0]['adjclose']
        retained_path=data/'raw'/symbol/'chart.json'
        retained=verified_json(retained_path,json.loads(retained_path.with_name('chart.json.capture.json').read_text()))['chart']['result'][0]
        retained_adj=retained['indicators']['adjclose'][0]['adjclose']
        raw_dates=[dt.datetime.fromtimestamp(t,dt.timezone.utc).date().isoformat() for t in raw['timestamp']]
        if raw_dates!=sessions:raise ValueError('New event capture changed the price calendar')
        dividends=[0.0]*n;unknown=[];price_changed=[];capital=[];nonstandard=[]
        for event in raw.get('events',{}).get('dividends',{}).values():
            day=dt.datetime.fromtimestamp(event['date'],dt.timezone.utc).date().isoformat()
            if day not in lookup:raise ValueError('Dividend on absent session')
            amount=event['amount']
            if not math.isfinite(amount) or amount<0:raise ValueError('Invalid cash distribution')
            dividends[lookup[day]]+=amount
        for event in raw.get('events',{}).get('capitalGains',{}).values():
            capital.append(lookup[dt.datetime.fromtimestamp(event['date'],dt.timezone.utc).date().isoformat()])
        for event in raw.get('events',{}).get('splits',{}).values():
            if not conventional_split(event):
                nonstandard.append(lookup[dt.datetime.fromtimestamp(event['date'],dt.timezone.utc).date().isoformat()])
        closes=[b['Close'] for b in bars];opens=[b['Open'] for b in bars]
        errors=[];old_errors=[]
        for i,b in enumerate(bars):
            if any(not math.isclose(b[k],quote[k.lower()][i],rel_tol=1e-7,abs_tol=1e-9) for k in ('Open','High','Low','Close')):price_changed.append(i)
            if i==0:continue
            if not all(v is not None and math.isfinite(v) and v>0 for v in (adj[i],adj[i-1],retained_adj[i],retained_adj[i-1])):unknown.append(i);continue
            expected=expected_adjustment_jump(closes[i-1],dividends[i])
            observed=(adj[i]/quote['close'][i])/(adj[i-1]/quote['close'][i-1])
            old_observed=(retained_adj[i]/closes[i])/(retained_adj[i-1]/closes[i-1])
            error=abs(math.log(observed/expected));old_error=abs(math.log(old_observed/expected))
            errors.append(error);old_errors.append(old_error)
            if max(error,old_error)>tolerance:unknown.append(i)
            if dividends[i] or error>tolerance or old_error>tolerance:
                actions.append({'symbol':symbol,'session':sessions[i],'splitAdjustedCashDividend':dividends[i],
                    'expectedFactorJump':expected,'newFactorJump':observed,'retainedFactorJump':old_observed,
                    'maxAbsLogError':max(error,old_error),'passes':max(error,old_error)<=tolerance})
        unknown=sorted(set(unknown+capital));nonstandard=sorted(nonstandard);price_profiles[symbol]={'unknown':unknown,'priceChanged':price_changed,'dividends':dividends}
        for day in sorted(dates):
            if day not in lookup:continue
            i=lookup[day];entry=i+1;exit_index=i+63
            if exit_index>=n:continue
            flags=[]
            if crosses_unexplained(unknown,entry,exit_index):flags.append('UnexplainedAdjustmentOrCapitalDistribution')
            if crosses_unexplained(nonstandard,entry,exit_index):flags.append('NonstandardVendorSplitNeedsReview')
            if any(entry<=j<=exit_index for j in price_changed):flags.append('ChangedVendorOhlc')
            cash=cash_return(closes,opens,dividends,entry,exit_index)
            price=closes[exit_index]/opens[entry]-1
            vendor=(adj[exit_index]/quote['close'][exit_index])/(adj[entry]/quote['close'][entry])*closes[exit_index]/opens[entry]-1
            monthly.append({'targetId':target_id,'symbol':symbol,'date':day,'cohort':issuers[symbol]['cohort'],'sector':issuers[symbol]['sector'],
                'entrySession':sessions[entry],'exitSession':sessions[exit_index],
                'priceReturn':price,'cashReinvestmentReturn':cash,'vendorAdjustedProxyReturn':vendor,
                'cashMinusPriceBps':(cash-price)*10000,'vendorProxyMinusCashBps':(vendor-cash)*10000,
                'distributionCountAfterEntry':sum(d>0 for d in dividends[entry+1:exit_index+1]),
                'entryExDateDividendExcluded':dividends[entry],
                'oldNetClass':sum(price-.002>b for b in (-.05,.05)),
                'cashNetClass':sum(cash-.002>b for b in (-.05,.05)),
                'returnStatus':'Quarantined' if flags else 'ScopedCashDistributionCheckPassed',
                'returnFlags':'|'.join(flags),
                'featureLookbackActionReview':crosses_unexplained(nonstandard,max(0,i-252),i)})
        audit.append({'symbol':symbol,'bars':n,'cashDividends':sum(d>0 for d in dividends),'splitEvents':len(raw.get('events',{}).get('splits',{})),
            'capitalGainEvents':len(capital),'nonstandardVendorSplits':len(nonstandard),'changedOhlcSessions':len(price_changed),'unexplainedAdjustmentSessions':len(unknown),
            'maxNewFactorLogError':max(errors),'maxRetainedFactorLogError':max(old_errors)})
        raw_indices[symbol]=raw_fact_index(json.loads((data/'sources/sec'/f'{symbol}.companyfacts.json').read_text()))
    write_csv(output/'issuer-action-checks.csv',audit);write_csv(output/'action-factor-checks.csv',actions)
    counters=collections.Counter();feature_checks=collections.Counter();max_errors=collections.defaultdict(float);failures=[];monthly_features={};trace_cache={}
    for snapshot in stream_array(snapshots):
        counters['snapshots']+=1;symbol=snapshot['Symbol'];decision=snapshot['DecisionAt'];deps=snapshot['Dependencies']
        replay=formula_values(snapshot);actual=dict(zip(snapshot['FeatureNames'],snapshot['Values']))
        source_fail=False
        for fact in deps:
            if fact['Concept'] not in TAGS:continue
            counters['auditedDependencies']+=1
            key=tuple(fact.get(k) for k in ('Issuer','Concept','PeriodStart','PeriodEnd','Version','Value','AvailableFrom'))
            if key not in trace_cache:trace_cache[key]=trace_dependency(fact,raw_indices[symbol],issuers[symbol]['cik'])
            if not trace_cache[key]:counters['rawDependencyMismatches']+=1;source_fail=True
            if not is_available(fact['AvailableFrom'],decision):counters['futureOrEqualPublicationDependencies']+=1;source_fail=True
        row_fail=False
        for name in FEATURES:
            a,b=actual[name],replay[name]
            feature_checks[name+'Rows']+=1
            if a is not None:feature_checks[name+'Present']+=1
            ok=(a is None and b is None) or (a is not None and b is not None and math.isclose(a,b,rel_tol=1e-10,abs_tol=1e-10))
            if a is not None and b is not None:max_errors[name]=max(max_errors[name],abs(a-b))
            if not ok:
                row_fail=True;feature_checks[name+'Mismatches']+=1
                if len(failures)<25:failures.append({'symbol':symbol,'decision':decision,'feature':name,'stored':a,'recomputed':b})
        if decision[:10] in dates:
            monthly_features[symbol,decision[:10]]={**{name:actual[name] for name in FEATURES},
                'fundamentalStatus':'Failed' if row_fail or source_fail else 'ScopedFormulaAndRawSourceCheckPassed'}
        if counters['snapshots']%20000==0:print('Audited snapshots',counters['snapshots'],flush=True)
    for row in monthly:
        f=monthly_features.get((row['symbol'],row['date']))
        row.update(f or {**dict.fromkeys(FEATURES),'fundamentalStatus':'MissingSnapshot'})
        row['fourFeaturesPresent']=bool(f and all(f[name] is not None for name in FEATURES))
        row['researchInputEligible']=row['returnStatus']=='ScopedCashDistributionCheckPassed' and row['fundamentalStatus']=='ScopedFormulaAndRawSourceCheckPassed' and row['fourFeaturesPresent'] and not row['featureLookbackActionReview']
    write_csv(output/'monthly-qualified-inputs.csv',monthly)
    summary={'status':'CompletedScopedQualification','targetId':target_id,'policy':policy,'actionSummary':audit,'fundamentalCounters':{**dict(counters),'rawDependencyMismatches':counters['rawDependencyMismatches'],'futureOrEqualPublicationDependencies':counters['futureOrEqualPublicationDependencies']},
        'featureChecks':dict(feature_checks),'maxAbsoluteFeatureErrors':dict(max_errors),'sampleFormulaFailures':failures,
        'uniqueRawDependenciesTraced':len(trace_cache),'monthlyMatureRows':len(monthly),
        'monthlyReturnQuarantined':sum(r['returnStatus']=='Quarantined' for r in monthly),
        'monthlyFeatureLookbackReview':sum(r['featureLookbackActionReview'] for r in monthly),
        'monthlyFourFeaturesPresent':sum(r['fourFeaturesPresent'] for r in monthly),
        'monthlyResearchInputEligible':sum(r['researchInputEligible'] for r in monthly),
        'classChangesFromCashDistributions':sum(r['oldNetClass']!=r['cashNetClass'] for r in monthly),
        'meanCashMinusPriceBps':sum(r['cashMinusPriceBps'] for r in monthly)/len(monthly),
        'maxAbsoluteVendorProxyMinusCashBps':max(abs(r['vendorProxyMinusCashBps']) for r in monthly),
        'limitations':['All checks use one price vendor; not independent price certification',
        'No historical universe or delisted proceeds reconstructed',
        'Not every noncash corporate action is necessarily visible in vendor adjustment factors',
        'Cash reinvestment is a declared research convention, not observed execution',
        'Filing-day availability is inherited reconstruction, not verified accession acceptance time',
        'Previously examined periods remain exploratory; no performance inference or model fitting performed']}
    write_json(output/'summary.json',summary)
    print(json.dumps({k:v for k,v in summary.items() if k not in ('policy','actionSummary','limitations')},indent=2))

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('data',type=Path);parser.add_argument('snapshots',type=Path);parser.add_argument('events',type=Path);parser.add_argument('output',type=Path)
    parser.add_argument('--adjustment-log-tolerance',type=float,default=2e-5)
    args=parser.parse_args()
    if not math.isfinite(args.adjustment_log_tolerance) or not 0<args.adjustment_log_tolerance<=2e-5:parser.error('Tolerance must be positive and no larger than the frozen 2e-5 policy')
    qualify(args.data,args.snapshots,args.events,args.output,args.adjustment_log_tolerance)
