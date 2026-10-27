"""Frozen, exploratory common-panel ranking comparison. No portfolio or serving changes."""
import argparse
import collections
import csv
import datetime as dt
import hashlib
import json
import math
from pathlib import Path
import numpy as np

MODELS=('Momentum','Fundamental','Ridge','LightGBM')
CLAIMS=(('Ridge','Momentum'),('Ridge','Fundamental'),('LightGBM','Momentum'),('LightGBM','Fundamental'))


def sha(path):
    digest=hashlib.sha256()
    with Path(path).open('rb') as source:
        for block in iter(lambda:source.read(1048576),b''):digest.update(block)
    return digest.hexdigest()


def ranks(values):
    values=np.asarray(values);order=np.argsort(values,kind='stable');result=np.empty(len(values),float)
    start=0
    while start<len(values):
        end=start+1
        while end<len(values) and values[order[end]]==values[order[start]]:end+=1
        result[order[start:end]]=(start+end-1)/2
        start=end
    return result


def spearman(x,y,weights=None):
    if weights is not None:
        x=np.repeat(x,weights);y=np.repeat(y,weights)
    if len(x)<2:return None
    a=ranks(x);b=ranks(y);a-=a.mean();b-=b.mean()
    denominator=np.linalg.norm(a)*np.linalg.norm(b)
    return float(a@b/denominator) if denominator>0 else None


def relative_target(returns):
    returns=np.asarray(returns,float)
    return returns-returns.mean()


def panel_outcomes_qualified(rows):
    return bool(rows) and all(r['returnStatus']=='ScopedCashDistributionCheckPassed' for r in rows)


def mature_rows(rows,cutoff):
    return [r for r in rows if r['exitSession']<cutoff and r['date']<cutoff]


def date_weights(rows):
    counts=collections.Counter(r['date'] for r in rows)
    return np.array([1/counts[r['date']] for r in rows])


def fit_ridge(x,y,weights,penalty):
    weights=weights/weights.sum()
    mean=weights@x;scale=np.sqrt(weights@((x-mean)**2));scale[scale==0]=1
    z=(x-mean)/scale;intercept=float(weights@y)
    coefficients=np.linalg.solve(z.T@(weights[:,None]*z)+penalty*np.eye(x.shape[1]),z.T@(weights*(y-intercept)))
    return {'mean':mean.tolist(),'scale':scale.tolist(),'intercept':intercept,'coefficients':coefficients.tolist()}


def ridge_predict(model,x):
    return model['intercept']+(x-model['mean'])/model['scale']@np.array(model['coefficients'])


def fundamental_score(x):
    signed=x[:,:4].copy();signed[:,3]*=-1
    return np.mean([ranks(signed[:,j])/(len(x)-1) for j in range(4)],axis=0)


def block_indices(rng,n,block):
    return np.array([(start+k)%n for start in rng.integers(n,size=math.ceil(n/block)) for k in range(block)][:n])


def write_json(path,value):
    path.write_text(json.dumps(value,indent=2,allow_nan=False)+'\n')


def write_csv(path,rows):
    with path.open('w',newline='') as output:
        writer=csv.DictWriter(output,fieldnames=list(rows[0]));writer.writeheader();writer.writerows(rows)


def prepare_rows(qualified_path,prices_path,events_path,protocol):
    series=json.loads(prices_path.read_text());all_symbols=sorted(s['Symbol'] for s in series)
    manifest=json.loads((events_path/'events-manifest.json').read_text());captures={m['symbol']:m for m in manifest}
    features={};maturities={}
    for s in series:
        bars=s['Bars'];dates=[b['Session'] for b in bars];indices={day:i for i,day in enumerate(dates)}
        path=events_path/'events'/f"{s['Symbol']}.json"
        if sha(path)!=captures[s['Symbol']]['sha256']:raise ValueError('Changed corporate-action input')
        raw=json.loads(path.read_text())['chart']['result'][0]
        dividends=np.zeros(len(bars))
        for event in raw.get('events',{}).get('dividends',{}).values():
            day=dt.datetime.fromtimestamp(event['date'],dt.timezone.utc).date().isoformat();dividends[indices[day]]+=event['amount']
        close=np.array([b['Close'] for b in bars]);log_index=np.zeros(len(bars))
        log_index[1:]=np.cumsum(np.log((close[1:]+dividends[1:])/close[:-1]))
        for i in range(252,len(bars)):
            day=dates[i]
            features[s['Symbol'],day]=[math.expm1(log_index[i]-log_index[i-20]),math.expm1(log_index[i]-log_index[i-60]),
                float(np.std(np.diff(log_index[i-20:i+1]),ddof=1)),math.expm1(log_index[i-21]-log_index[i-252])]
            if i+63<len(bars):maturities[s['Symbol'],day]=(dates[i+1],dates[i+63])
    qualified=list(csv.DictReader(qualified_path.open()));by_date=collections.defaultdict(list)
    fundamental_names=protocol['features'][:4]
    for row in qualified:
        if row['targetId']!=protocol['upstreamTargetId']:raise ValueError('Wrong upstream target identity')
        if row['fundamentalStatus']!='ScopedFormulaAndRawSourceCheckPassed' or row['featureLookbackActionReview']!='False':continue
        if any(row[name]=='' or not math.isfinite(float(row[name])) for name in fundamental_names):continue
        key=(row['symbol'],row['date'])
        if key not in features:continue
        if maturities[key]!=(row['entrySession'],row['exitSession']):raise ValueError('Maturity does not match native price calendar')
        row={**row,'features':[float(row[name]) for name in fundamental_names]+features[key],
             'grossReturn':float(row['cashReinvestmentReturn'])}
        by_date[row['date']].append(row)
    panels=[];admission=[]
    for day,panel in sorted(by_date.items()):
        panel=sorted(panel,key=lambda r:r['symbol'])
        if len({r['symbol'] for r in panel})!=len(panel):raise ValueError('Duplicate panel member')
        reason='Passed'
        if len(panel)<protocol['panel']['minimumNames']:reason='InsufficientDecisionEligibleNames'
        elif not panel_outcomes_qualified(panel):reason='WholeDateUnqualifiedFutureOutcome'
        admission.append({'date':day,'decisionEligibleNames':len(panel),'status':reason,'symbols':'|'.join(r['symbol'] for r in panel)})
        if reason!='Passed':continue
        target=relative_target([r['grossReturn'] for r in panel])
        for row,label in zip(panel,target):panels.append({**row,'target':float(label)})
    return panels,admission,all_symbols


def monthly_metrics(rows):
    groups=collections.defaultdict(list)
    for row in rows:groups[row['date']].append(row)
    output=[]
    for day,panel in sorted(groups.items()):
        target=np.array([r['target'] for r in panel]);gross=np.array([r['grossReturn'] for r in panel]);q=math.ceil(len(panel)/4)
        for model in MODELS:
            scores=np.array([r[model] for r in panel]);ic=spearman(scores,target)
            order=sorted(range(len(panel)),key=lambda i:(scores[i],panel[i]['symbol']))
            top=order[-q:];bottom=order[:q]
            sectors=collections.Counter(panel[i]['sector'] for i in top)
            output.append({'date':day,'fold':panel[0]['fold'],'model':model,'names':len(panel),'ic':ic,
                'topBottomSpread':float(gross[top].mean()-gross[bottom].mean()),
                'topMinusPanelReturn':float(gross[top].mean()-gross.mean()),
                'maximumTopSectorWeight':max(sectors.values())/q,
                'mse':float(np.mean((scores-target)**2)) if model in ('Ridge','LightGBM') else None,
                'zeroForecastMse':float(np.mean(target**2)),
                'topSymbols':'|'.join(panel[i]['symbol'] for i in top),'topSectors':'|'.join(panel[i]['sector'] for i in top)})
    return output


def bootstrap(rows,protocol,symbols):
    cfg=protocol['uncertainty'];rng=np.random.default_rng(cfg['seed'])
    calendar=[f'{year}-{month:02}' for year in range(2024,2027) for month in range(1,13) if (year,month)<=(2026,6)]
    groups=collections.defaultdict(list)
    for row in rows:groups[row['date'][:7]].append(row)
    prepared={}
    for month,panel in groups.items():
        prepared[month]=(np.array([symbols.index(r['symbol']) for r in panel]),np.array([r['target'] for r in panel]),{m:np.array([r[m] for r in panel]) for m in MODELS})
    accepted=[];rejected=0;attempts=0
    while len(accepted)<cfg['replicates'] and attempts<10000:
        attempts+=1
        draw=block_indices(rng,len(calendar),cfg['calendarBlockMonths'])
        cluster_weights=np.bincount(rng.integers(len(symbols),size=len(symbols)),minlength=len(symbols))
        sampled=[];invalid=False
        for month in set(calendar[i] for i in draw):
            if month not in prepared:continue
            index,target,scores=prepared[month];weights=cluster_weights[index]
            values={m:spearman(scores[m],target,weights) for m in MODELS}
            if any(v is None for v in values.values()):invalid=True;break
            count=sum(calendar[i]==month for i in draw)
            sampled.extend([[values[a]-values[b] for a,b in CLAIMS]]*count)
        if invalid or not sampled:rejected+=1;continue
        accepted.append(np.mean(sampled,axis=0))
        if len(accepted)%1000==0:print('Bootstrap replicates',len(accepted),flush=True)
    if len(accepted)!=cfg['replicates']:raise ValueError('Too few identifiable bootstrap draws; no inference')
    alpha=(1-cfg['twoSidedIntervalLevel'])/2
    intervals=np.quantile(np.array(accepted),[alpha,1-alpha],axis=0).T
    return intervals,{'accepted':len(accepted),'rejected':rejected,'attempts':attempts,'rejectionFraction':rejected/attempts}


def run(qualified,qualification_policy,prices,events,protocol_path,output):
    import lightgbm as lgb
    import scipy
    protocol=json.loads(protocol_path.read_text())
    actual_versions={'numpy':np.__version__,'lightgbm':lgb.__version__,'scipy':scipy.__version__}
    if actual_versions!=protocol['versions']:raise ValueError('Runtime differs from registered versions')
    inputs={'qualifiedRows':qualified,'qualificationPolicy':qualification_policy,'prices':prices,'eventsManifest':events/'events-manifest.json'}
    for name,path in inputs.items():
        if sha(path)!=protocol['inputHashes'][name]:raise ValueError('Input hash mismatch: '+name)
    output.mkdir(parents=True,exist_ok=False)
    write_json(output/'registration.json',{'protocol':protocol,'protocolSha256':sha(protocol_path),'scriptSha256':sha(Path(__file__)),'versions':actual_versions})
    rows,admission,symbols=prepare_rows(qualified,prices,events,protocol)
    write_csv(output/'date-admission.csv',admission)
    write_json(output/'prepared-rows.json',rows)
    evaluated=[];fit_summaries=[]
    for cutoff in protocol['fit']['cutoffs']:
        year=cutoff[:4]
        training=mature_rows([r for r in rows if r['date']>=protocol['fit']['firstDecision']],cutoff)
        if len({r['date'] for r in training})<protocol['fit']['minimumDateCount']:raise ValueError('Insufficient fixed training-date support')
        test=[r for r in rows if r['date'][:4]==year and protocol['evaluation']['start']<=r['date']<protocol['evaluation']['endExclusive']]
        x=np.array([r['features'] for r in training]);y=np.array([r['target'] for r in training]);weights=date_weights(training)
        ridge=fit_ridge(x,y,weights,protocol['fit']['ridgeL2'])
        params=dict(protocol['lightgbm']);iterations=params.pop('num_iterations')
        booster=lgb.train(params,lgb.Dataset(x,label=y,weight=weights,feature_name=protocol['features']),num_boost_round=iterations)
        booster.save_model(str(output/f'{year}-lightgbm.txt'))
        write_json(output/f'{year}-ridge.json',ridge)
        support={'year':year,'fitCutoff':cutoff,'rows':len(training),'dates':len(set(r['date'] for r in training)),
            'firstDecision':min(r['date'] for r in training),'lastDecision':max(r['date'] for r in training),
            'lastLabelMaturity':max(r['exitSession'] for r in training),'trainPartitionSha256':hashlib.sha256(json.dumps([(r['symbol'],r['date'],r['target']) for r in training],separators=(',',':')).encode()).hexdigest(),
            'testDates':len(set(r['date'] for r in test)),'treeCount':booster.num_trees(),
            'lightgbmGainImportance':dict(zip(protocol['features'],booster.feature_importance(importance_type='gain').tolist()))}
        fit_summaries.append(support);write_json(output/f'{year}-support.json',support)
        xt=np.array([r['features'] for r in test]);ridge_scores=ridge_predict(ridge,xt);tree_scores=booster.predict(xt,num_threads=1)
        test_groups=collections.defaultdict(list)
        for i,row in enumerate(test):
            row={**row,'fold':year+('H1' if row['date'][5:7]<'07' else 'H2'),'Ridge':float(ridge_scores[i]),'LightGBM':float(tree_scores[i]),'Momentum':row['features'][7]}
            test_groups[row['date']].append(row)
        for panel in test_groups.values():
            scores=fundamental_score(np.array([r['features'] for r in panel]))
            evaluated.extend({**r,'Fundamental':float(score)} for r,score in zip(panel,scores))
        print('Completed annual fit',year,support['rows'],'rows',support['dates'],'dates; test dates',support['testDates'],flush=True)
    write_json(output/'predictions.json',evaluated)
    metrics=monthly_metrics(evaluated);write_csv(output/'monthly-metrics.csv',metrics)
    if any(r['ic'] is None for r in metrics):raise ValueError('Undefined original ranking statistic; no date dropping or inference')
    aggregate={m:{key:float(np.mean([r[key] for r in metrics if r['model']==m])) for key in ('ic','topBottomSpread','topMinusPanelReturn','maximumTopSectorWeight','zeroForecastMse')} for m in MODELS}
    for m in ('Ridge','LightGBM'):aggregate[m]['mse']=float(np.mean([r['mse'] for r in metrics if r['model']==m]))
    intervals,boot=bootstrap(evaluated,protocol,symbols)
    folds={m:{f:float(np.mean([r['ic'] for r in metrics if r['model']==m and r['fold']==f])) for f in sorted(set(r['fold'] for r in metrics))} for m in MODELS}
    claims=[]
    for (a,b),interval in zip(CLAIMS,intervals):
        positive=sum(folds[a][f]>folds[b][f] for f in folds[a])
        claims.append({'model':a,'reference':b,'meanIcGain':aggregate[a]['ic']-aggregate[b]['ic'],'interval':interval.tolist(),
            'positiveFolds':positive,'passesExploratoryGate':bool(interval[0]>0 and positive>=protocol['gate']['positiveFoldCount'] and boot['rejectionFraction']<=.05)})
    candidates=[m for m in ('Ridge','LightGBM') if all(c['passesExploratoryGate'] for c in claims if c['model']==m)]
    summary={'scope':protocol['scope'],'status':'CompletedExploratoryComparison','rows':len(evaluated),'dates':len(set(r['date'] for r in evaluated)),
        'issuerCount':len(set(r['symbol'] for r in evaluated)),'fits':fit_summaries,'metrics':aggregate,'foldIc':folds,'claims':claims,'bootstrap':boot,
        'exploratoryCandidates':candidates,'noPromotion':True,'noStrategyPnl':True}
    write_json(output/'summary.json',summary);print(json.dumps(summary,indent=2))


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    for name in ('qualified','qualification_policy','prices','events','protocol','output'):parser.add_argument(name,type=Path)
    args=parser.parse_args();run(args.qualified,args.qualification_policy,args.prices,args.events,args.protocol,args.output)
