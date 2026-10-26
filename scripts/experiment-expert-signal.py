"""Retrospective falsification of frozen standalone experts; no production selection."""
import argparse
import collections
import datetime as dt
import hashlib
import json
import math
from pathlib import Path
import platform

BASELINES = ('Uniform', 'HistoricalPrior', 'Momentum', 'Linear')
EXPERTS = ('TechnicalRaw', 'FundamentalRaw', 'MacroRaw')
FEATURES = ('return20', 'return60', 'volatility20')


def time(value):
    result = dt.datetime.fromisoformat(value.replace('Z', '+00:00'))
    return result.replace(tzinfo=dt.timezone.utc) if result.tzinfo is None else result.astimezone(dt.timezone.utc)


def sha(path):
    with Path(path).open('rb') as handle:
        return hashlib.file_digest(handle, 'sha256').hexdigest()


def verify_hash(path, expected):
    if sha(path).lower() != expected.lower():
        raise ValueError(f'Frozen input changed: {path}')


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(',', ':'), allow_nan=False).encode()).hexdigest()


def read(path):
    return json.loads(Path(path).read_text())


def save(path, value):
    with Path(path).open('x') as handle:
        json.dump(value, handle, indent=2, allow_nan=False)


def distribution(values):
    if len(values) != 3 or any(not math.isfinite(v) or v < 0 for v in values) or abs(sum(values)-1) > 1e-9:
        raise ValueError('Finite ordered three-class probabilities required')


def temperature(values, inverse):
    distribution(values)
    if not math.isfinite(inverse) or inverse <= 0 or any(v <= 0 for v in values):
        raise ValueError('Positive probabilities and inverse temperature required')
    logits = [inverse*math.log(v) for v in values]
    maximum = max(logits)
    result = [math.exp(v-maximum) for v in logits]
    return [v/sum(result) for v in result]


def partitions(rows, development, calibration_start, test_start):
    calibration_start, test_start = time(calibration_start), time(test_start)
    if calibration_start >= test_start:
        raise ValueError('Ordered fitting and validation required')
    keys = set()
    for row in rows:
        key = (row['Symbol'], time(row['DecisionAt']))
        if key in keys or key[0] not in development or not key[1] < time(row['LabelAvailableAt']):
            raise ValueError('Unique development-only rows and strictly later label maturity required')
        if row['Class'] not in range(3) or len(row['Features']) != 3 or any(not math.isfinite(v) for v in row['Features']):
            raise ValueError('Finite fixed features and ordered labels required')
        keys.add(key)
    training = [r for r in rows if time(r['LabelAvailableAt']) < calibration_start]
    validation = [r for r in rows if time(r['DecisionAt']) >= calibration_start and time(r['LabelAvailableAt']) < test_start]
    if not training or not validation:
        raise ValueError('Nonempty independently purged fitting and validation required')
    return training, validation


def weights(rows):
    counts = collections.Counter(time(row['DecisionAt']) for row in rows)
    return [1/counts[time(row['DecisionAt'])] for row in rows]


def bucket(features):
    return sum(features[1] > bound for bound in (-.05, .05))


def fit_counts(rows):
    if not rows:
        raise ValueError('Fitting rows required')
    prior = [1.0]*3
    buckets = [[1.0]*3 for _ in range(3)]
    for row, weight in zip(rows, weights(rows)):
        prior[row['Class']] += weight
        buckets[bucket(row['Features'])][row['Class']] += weight
    return dict(Prior=[v/sum(prior) for v in prior], Buckets=[[v/sum(b) for v in b] for b in buckets],
                Pseudocount=1, Weighting='One total unit per market date; global across issuers')


def count_forecast(model, features):
    return model['Buckets'][bucket(features)]


def fit_linear(rows, l2):
    import numpy as np
    if not rows or {r['Class'] for r in rows} != {0,1,2} or not math.isfinite(l2) or l2 <= 0:
        raise ValueError('Three supported classes and positive fixed regularization required')
    x = np.asarray([r['Features'] for r in rows], dtype=float)
    if x.ndim != 2 or x.shape[1] != 3 or not np.isfinite(x).all():
        raise ValueError('Three finite features required')
    w = np.asarray(weights(rows)); w /= w.sum()
    mean = w @ x
    scale = np.sqrt(w @ ((x-mean)**2)); scale[scale < 1e-12] = 1
    x = np.column_stack((np.ones(len(rows)), (x-mean)/scale))
    labels = np.asarray([r['Class'] for r in rows])
    target = np.eye(3)[labels]
    beta = np.zeros((2,4))
    def probabilities(value):
        logits = np.column_stack((x @ value.T, np.zeros(len(x))))
        logits -= logits.max(axis=1, keepdims=True)
        p = np.exp(logits)
        return p/p.sum(axis=1, keepdims=True)
    def objective(value):
        p = probabilities(value)
        return float(-(w*np.log(np.maximum(1e-12, p[np.arange(len(x)),labels]))).sum()+.5*l2*(value[:,1:]**2).sum())
    gradient_norm = None
    for iteration in range(100):
        p = probabilities(beta)
        gradient = ((w[:,None]*(p[:,:2]-target[:,:2])).T @ x)
        gradient[:,1:] += l2*beta[:,1:]
        gradient_norm = float(np.abs(gradient).max())
        if gradient_norm <= 1e-7:
            break
        hessian = np.zeros((8,8))
        for k in range(2):
            for j in range(2):
                hessian[4*k:4*k+4,4*j:4*j+4] = x.T @ ((w*p[:,k]*((k==j)-p[:,j]))[:,None]*x)
            hessian[4*k:4*k+4,4*k:4*k+4] += np.diag([0,l2,l2,l2])
        step = np.linalg.solve(hessian+np.eye(8)*1e-10, gradient.ravel()).reshape(2,4)
        old = objective(beta)
        for shrink in range(21):
            rate = 2.0**(-shrink)
            candidate = beta-rate*step
            if objective(candidate) <= old-1e-4*rate*float((gradient*step).sum()):
                beta = candidate
                break
        else:
            raise ValueError('Frozen linear optimizer failed line search')
    else:
        raise ValueError('Frozen linear optimizer did not converge')
    return dict(Features=FEATURES, Mean=mean.tolist(), Scale=scale.tolist(), Coefficients=beta.tolist(),
                ReferenceClass=2, L2=l2, Iterations=iteration, GradientNorm=gradient_norm, Objective=objective(beta),
                Optimizer='DampedNewton;100Iterations;21ArmijoSteps;GradientTolerance1e-7', TrainingRows=len(rows))


def predict_linear(model, values):
    import numpy as np
    x = (np.asarray(values)-np.asarray(model['Mean']))/np.asarray(model['Scale'])
    x = np.column_stack((np.ones(len(x)),x))
    logits = np.column_stack((x @ np.asarray(model['Coefficients']).T, np.zeros(len(x))))
    logits -= logits.max(axis=1, keepdims=True)
    p = np.exp(logits)
    return (p/p.sum(axis=1,keepdims=True)).tolist()


def metrics(rows, field):
    dates = collections.defaultdict(list)
    for row in rows:
        p = row['Forecasts'][field]
        distribution(p)
        label = row['Class']
        dates[time(row['DecisionAt'])].append((-math.log(max(1e-12,p[label])), sum((v-(i==label))**2 for i,v in enumerate(p)),
                                               float(max(range(3),key=p.__getitem__)==label)))
    if not dates:
        raise ValueError('Evaluation observations required')
    averages = [[sum(v[i] for v in date)/len(date) for i in range(3)] for date in dates.values()]
    return dict(Rows=len(rows),Dates=len(dates),**{name:sum(v[i] for v in averages)/len(averages) for i,name in enumerate(('LogLoss','Brier','Accuracy'))})


def select_baseline(validation):
    names = [name for name in BASELINES if all(name in r['Forecasts'] for r in validation)]
    scores = {name:metrics(validation,name) for name in names}
    if not scores:
        raise ValueError('Pre-test validation forecasts required')
    selected = min(names,key=lambda name:(scores[name]['LogLoss'],scores[name]['Brier'],BASELINES.index(name)))
    return selected,scores


def uncertainty(rows, expert, baseline, resamples, block, seed, family):
    import numpy as np
    if resamples < 2 or block < 1 or family < 1:
        raise ValueError('Explicit resampling policy required')
    groups = collections.defaultdict(dict)
    symbols = sorted({r['Symbol'] for r in rows})
    for row in rows:
        key = (time(row['DecisionAt']),row['Symbol'])
        if key in groups[row['Fold']]:
            raise ValueError('Duplicate paired observation')
        distribution(row['Forecasts'][expert]); distribution(row['Forecasts'][baseline])
        label = row['Class']
        groups[row['Fold']][key] = math.log(max(1e-12,row['Forecasts'][expert][label]))-math.log(max(1e-12,row['Forecasts'][baseline][label]))
    arrays = []
    for fold in sorted(groups):
        group = groups[fold]
        dates = sorted({date for date,_ in group})
        if len(group) != len(dates)*len(symbols):
            raise ValueError('Balanced common-date issuer panel required for joint cluster inference')
        arrays.append(np.array([[group[(date,s)] for s in symbols] for date in dates]))
    rng = np.random.default_rng(seed)
    date_only, joint = [], []
    denominator = sum(len(a) for a in arrays)
    for _ in range(resamples):
        issuers = rng.integers(0,len(symbols),size=len(symbols))
        a_sum,b_sum = 0.0,0.0
        for a in arrays:
            starts = rng.integers(0,len(a),size=math.ceil(len(a)/block))
            indices = ((starts[:,None]+np.arange(block))%len(a)).ravel()[:len(a)]
            selected = a[indices]
            a_sum += float(selected.mean(axis=1).sum())
            b_sum += float(selected[:,issuers].mean(axis=1).sum())
        date_only.append(a_sum/denominator); joint.append(b_sum/denominator)
    return dict(DateOnly95Interval=np.quantile(date_only,[.025,.975]).tolist(),
                JointBonferroniInterval=np.quantile(joint,[.05/(2*family),1-.05/(2*family)]).tolist(),
                IssuerClusters=len(symbols),BlockSessions=block,Resamples=resamples,Seed=seed,Family=family,
                Interpretation='Descriptive retrospective intervals; shared dates and issuer clusters; no fresh confirmation')


def passes_gate(nll_gain, brier_gain, positive_folds, positive_issuers, interval, prior_gain):
    return bool(nll_gain > 0 and prior_gain > 0 and brier_gain >= 0 and positive_folds >= 4 and positive_issuers >= 6 and interval[0] > 0)


def market_rows(series, request):
    import numpy as np
    horizon = request['Horizons'][0]
    rows = []
    for item in series:
        bars = item['Bars']
        if item['Currency'] != 'USD' or item['PriceConvention'] != 'SplitAdjustedOHLCNoDividends':
            raise ValueError('Qualified USD split-adjusted price convention required')
        dates = [time(b['AvailableAt']) for b in bars]
        if len(set(dates)) != len(dates) or dates != sorted(dates):
            raise ValueError('Unique ordered price observations required')
        close = np.array([b['Close'] for b in bars]); opening = np.array([b['Open'] for b in bars])
        if not np.isfinite(close).all() or not np.isfinite(opening).all() or min(close.min(),opening.min()) <= 0:
            raise ValueError('Finite positive prices required')
        returns = np.log(close[1:]/close[:-1])
        vol = np.full(len(close),np.nan)
        vol[20:] = np.std(np.lib.stride_tricks.sliding_window_view(returns,20),axis=1,ddof=1)
        for index in range(219,len(bars)-horizon['HorizonSessions']):
            end = index+horizon['HorizonSessions']
            if dates[index] < time(request['ObservationStart']) or dates[end] > time(request['EvaluationCutoff']):
                continue
            value = close[end]/opening[index+1]*(1-horizon['RoundTripCostBps']/10000)-1
            label = int(sum(value > b if horizon['BoundaryRule']=='UpperInclusive' else value >= b for b in horizon['Boundaries']))
            features = np.asarray([close[index]/close[index-20]-1,close[index]/close[index-60]-1,vol[index]],dtype=np.float32).astype(float).tolist()
            rows.append(dict(Symbol=item['Symbol'],DecisionAt=dates[index].isoformat(),LabelAvailableAt=dates[end].isoformat(),Class=label,Features=features))
    return rows


def key(row):
    return row['Symbol'],time(row['DecisionAt'])


def run(base, meta, prices, protocol_path, output):
    import numpy as np
    if output.exists():
        raise FileExistsError('A fresh experiment output is required')
    protocol = read(protocol_path)
    roots = {'Base':base,'Meta':meta,'Prices':prices.parent}
    for name,files in protocol['Inputs'].items():
        for path,expected in files.items():
            verify_hash(roots[name]/path,expected)
    if protocol['Experts'] != list(EXPERTS) or protocol['Baselines'] != list(BASELINES) or protocol['TargetHorizonSessions'] != 63:
        raise ValueError('The frozen three-expert, four-reference 63-session experiment is required')
    verify_hash(prices,protocol['Inputs']['Prices']['series.json'])
    plan = read(base/'plan.json'); request=plan['Request']; horizon=request['Horizons'][0]
    development=set(request['DevelopmentSymbols']); external=set(request['ExternalSymbols'])
    if development & external or len(external)!=8 or len(development)!=12 or len(request['Horizons'])!=1:
        raise ValueError('Frozen disjoint 12/8 issuer cohorts required')
    if read(base/'data-certificate.json')['Status']!='PassedScopedResearchChecks' or read(base/'replay-verification.json')['MaximumProbabilityError']!=0:
        raise ValueError('Upstream scoped data qualification and native source replay required')
    market=market_rows(read(prices),request); market_index={key(r):r for r in market}
    source=read(base/'observations.json'); source_index={(r['Symbol'],time(r['DecisionAt']),r['Fold']):r for r in source}
    if len(source_index)!=len(source):raise ValueError('Duplicate retained source forecasts')
    retained=read(meta/'observations.json')
    if len({(r['Symbol'],time(r['DecisionAt']),r['Fold']) for r in retained})!=len(retained):raise ValueError('Duplicate retained final forecasts')
    output.mkdir(parents=True)
    save(output/'registration.json',dict(Protocol=protocol,ProtocolSha256=sha(protocol_path),Python=platform.python_version(),Numpy=np.__version__,
        Interpretation='Retrospective diagnostic registered before new baseline fits; outer periods already inspected',ProducerCommit=protocol['ProducerCommit']))
    observations=[]; selections=[]
    for fold in request['Folds']:
        if fold.get('IsOofHistoryOnly',False):continue
        test_start=time(fold['TestStart']);calibration_start=test_start.replace(year=test_start.year-1)
        training,validation=partitions([r for r in market if r['Symbol'] in development],development,calibration_start.isoformat(),test_start.isoformat())
        counts=fit_counts(training);linear=fit_linear(training,protocol['LinearL2'])
        def forecast(rows):
            linears=predict_linear(linear,[r['Features'] for r in rows])
            return [dict(r,Forecasts=dict(Uniform=[1/3]*3,HistoricalPrior=counts['Prior'],Momentum=count_forecast(counts,r['Features']),Linear=p)) for r,p in zip(rows,linears)]
        scored_validation=forecast(validation)
        selected,scores=select_baseline(scored_validation)
        fit=dict(Fold=fold['Id'],CalibrationStart=calibration_start.isoformat(),TestStart=test_start.isoformat(),
                 TrainingRows=len(training),ValidationRows=len(validation),TrainingHash=digest(training),ValidationHash=digest(validation),
                 TrainingKnowledgeThrough=max(r['LabelAvailableAt'] for r in training),SelectionKnowledgeThrough=max(r['LabelAvailableAt'] for r in validation),
                 Counts=counts,Linear=linear,Selected=selected,ValidationMetrics=scores,Policy='Global coefficients and probabilities for all issuers; no issuer-specific fallback')
        save(output/(fold['Id']+'-baseline.json'),fit); selections.append(fit)
        original=[r for r in retained if r['Fold']==fold['Id'] and r['Macro'] is not None]
        tests=[market_index[key(r)] for r in original]
        predicted=forecast(tests)
        folder=base/(horizon['Name']+'-'+fold['Id'])
        technical=read(folder/'technical.model.json');fundamental=read(folder/'fundamental.model.json')
        macro=read(meta/('macro-'+fold['TestStart'][:10]+'.model.json'))
        if time(macro['TrainingKnowledgeThrough'])>=calibration_start or time(macro['CalibrationStart'])!=calibration_start:
            raise ValueError('Macro fitting and calibration must preserve the frozen calendar')
        if set(technical['AssetTrainingFrequencies'])-development or time(technical['TrainingKnowledgeThrough'])>=calibration_start or time(fundamental['TrainingKnowledgeThrough'])>=calibration_start:
            raise ValueError('Development-only fitting before calibration required')
        for model,known in [(technical,'CalibrationKnowledgeThrough'),(fundamental,'CalibrationKnowledgeThrough'),(macro,'KnowledgeThrough')]:
            if time(model[known])>=test_start:raise ValueError('Producer knowledge enters outer test')
        for native,row in zip(original,predicted):
            expected_cohort='Development' if native['Symbol'] in development else 'ExternalAsset'
            if native['Cohort']!=expected_cohort or native['Symbol'] not in development|external:
                raise ValueError('Issuer cohort differs from the frozen universe')
            producer=source_index[(native['Symbol'],time(native['DecisionAt']),fold['Id'])]
            if native['Class']!=row['Class'] or producer['Class']!=row['Class'] or time(producer['LabelAvailableAt'])!=time(row['LabelAvailableAt']):
                raise ValueError('Independent session-based label replay failed')
            if native['Technical']!=producer['Technical'] or native['Fundamental']!=producer['Fundamental'] or native['MacroModelId']!=macro['Id']:
                raise ValueError('Frozen forecast lineage differs')
            if producer['TechnicalModelId']!=technical['Id'] or producer['FundamentalModelId']!=fundamental['Id']:
                raise ValueError('Frozen source producer differs')
            row['Fold']=fold['Id'];row['Cohort']=native['Cohort'];row['SelectedBaselineName']=selected
            row['Forecasts'].update(SelectedBaseline=row['Forecasts'][selected],TechnicalRaw=producer['TechnicalRaw'],FundamentalRaw=producer['FundamentalRaw'],
                MacroRaw=temperature(native['Macro'],1/macro['InverseTemperature']),TechnicalSelected=native['Technical'],FundamentalCalibrated=native['Fundamental'],MacroCalibrated=native['Macro'])
            for p in row['Forecasts'].values():distribution(p)
            observations.append(row)
        print(f"{fold['Id']}: {len(tests)} complete paired forecasts; baseline selected before test: {selected}",flush=True)
    if len(observations)!=protocol['ExpectedCompleteRows'] or sum(r['Cohort']=='ExternalAsset' for r in observations)!=protocol['ExpectedExternalRows']:
        raise ValueError('Matched evaluation population changed')
    save(output/'observations.json',observations)
    fields=list(BASELINES)+['SelectedBaseline']+list(EXPERTS)+['TechnicalSelected','FundamentalCalibrated','MacroCalibrated']
    cohorts={}
    for cohort in ['Development','ExternalAsset']:
        subset=[r for r in observations if r['Cohort']==cohort]
        cohorts[cohort]=dict(Metrics={name:metrics(subset,name) for name in fields},
            PerFold={fold:{name:metrics([r for r in subset if r['Fold']==fold],name) for name in fields} for fold in sorted({r['Fold'] for r in subset})},
            PerIssuer={s:{name:metrics([r for r in subset if r['Symbol']==s],name) for name in fields} for s in sorted({r['Symbol'] for r in subset})})
    claims={};primary=[r for r in observations if r['Cohort']=='ExternalAsset'];c=cohorts['ExternalAsset']
    for expert in EXPERTS:
        gain=c['Metrics']['SelectedBaseline']['LogLoss']-c['Metrics'][expert]['LogLoss']
        prior_gain=c['Metrics']['HistoricalPrior']['LogLoss']-c['Metrics'][expert]['LogLoss']
        brier_gain=min(c['Metrics'][b]['Brier']-c['Metrics'][expert]['Brier'] for b in ['SelectedBaseline','HistoricalPrior'])
        positive_folds=sum(v['SelectedBaseline']['LogLoss']>v[expert]['LogLoss'] for v in c['PerFold'].values())
        positive_issuers=sum(v['SelectedBaseline']['LogLoss']>v[expert]['LogLoss'] for v in c['PerIssuer'].values())
        interval=uncertainty(primary,expert,'SelectedBaseline',protocol['BootstrapResamples'],63,protocol['Seed'],3)
        claims[expert]=dict(NllGainVsSelected=gain,NllGainVsPrior=prior_gain,BrierGainVsBothMinimum=brier_gain,
            PositiveFolds=positive_folds,PositiveIssuers=positive_issuers,Uncertainty=interval,
            PassesExploratoryGate=passes_gate(gain,brier_gain,positive_folds,positive_issuers,interval['JointBonferroniInterval'],prior_gain),
            LeaveOneIssuerOut={s:metrics([r for r in primary if r['Symbol']!=s],'SelectedBaseline')['LogLoss']-metrics([r for r in primary if r['Symbol']!=s],expert)['LogLoss'] for s in sorted(external)})
    result=dict(Status='ExploratoryCandidateNeedsFreshConfirmation' if any(c['PassesExploratoryGate'] for c in claims.values()) else 'NoExpertPassesFrozenSignalGate',
        Claims=claims,Cohorts=cohorts,Selections=[dict(Fold=s['Fold'],Selected=s['Selected'],TrainingKnowledgeThrough=s['TrainingKnowledgeThrough'],SelectionKnowledgeThrough=s['SelectionKnowledgeThrough']) for s in selections],
        MatchedRows=len(observations),ExternalRows=len(primary),ProtocolSha256=sha(protocol_path),PredictiveValidation='NotEstablished',EconomicValidation='NotEvaluated',
        Limitations=['Reused outer tests; registration is retrospective, not fresh confirmation','Eight external survivor-selected US equity issuers',
                     'Overlapping 63-session labels; half-year folds contain few independent horizon-length blocks','Single-vendor no-dividend prices and historical reconstruction inherited from scoped upstream qualification',
                     'Macro raw is the analytic inverse temperature transform; native parity must be checked independently','No new aggregation, tuning or production activation in this experiment'])
    save(output/'summary.json',result)
    print(result['Status'],flush=True)


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    for name in ['base','meta','prices','protocol','output']:parser.add_argument(name,type=Path)
    args=parser.parse_args();run(args.base,args.meta,args.prices,args.protocol,args.output)
