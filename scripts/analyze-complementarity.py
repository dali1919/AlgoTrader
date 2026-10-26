"""Retrospective paired expert diagnostics. No evaluation label selects a reference."""
import argparse
import collections
import datetime as dt
import hashlib
import importlib.util
import itertools
import json
import math
import random
from pathlib import Path


def load_module(name, filename):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


macro = load_module('macro_analysis', 'analyze-macro-meta.py')
expanded = load_module('expanded_analysis', 'analyze-expanded-learning.py')
EXPERTS = ('Technical', 'Fundamental', 'Macro')


def time(value):
    return dt.datetime.fromisoformat(value.replace('Z', '+00:00')).replace(tzinfo=dt.timezone.utc) if 'T' not in value else dt.datetime.fromisoformat(value.replace('Z', '+00:00'))


def mix(probabilities, weights):
    return [sum(weight * p[i] for p, weight in zip(probabilities, weights)) for i in range(3)]


def date_weights(rows, decision):
    counts = collections.Counter(decision(row) for row in rows)
    return [1 / counts[decision(row)] for row in rows]


def fit_references(rows, calibration_start, test_start, development):
    calibration_start, test_start = time(calibration_start), time(test_start)
    keys = set()
    for row in rows:
        signal = row['Input']['Technical']
        key = (signal['Symbol'], time(signal['DecisionAt']))
        known = time(row['LabelAvailableAt'])
        if row['Class'] not in range(3):
            raise ValueError('Ordered three-class label required')
        if key in keys or key[0] not in development or not key[1] < known < test_start or row['Input']['Origin'] != 'OutOfSample':
            raise ValueError('Unique mature development OOF rows required')
        for field in EXPERTS:
            expert = row['Input'][field]
            if expert is None or time(expert['KnowledgeThrough']) >= key[1]:
                raise ValueError('Every expert must predate its OOF decision')
            p = expert['Probabilities']
            if len(p) != 3 or any(not math.isfinite(v) or v < 0 for v in p) or abs(sum(p) - 1) > 1e-6:
                raise ValueError('Finite ordered three-class probabilities required')
        keys.add(key)
    train = [row for row in rows if time(row['Input']['Technical']['DecisionAt']) < calibration_start and time(row['LabelAvailableAt']) < calibration_start]
    calibration = [row for row in rows if time(row['Input']['Technical']['DecisionAt']) >= calibration_start]
    if not train or not calibration:
        raise ValueError('Independent fitting and calibration required')
    weights = date_weights(train, lambda row: row['Input']['Technical']['DecisionAt'])
    counts = [1.0 + sum(w for row, w in zip(train, weights) if row['Class'] == c) for c in range(3)]
    prior = [count / sum(counts) for count in counts]
    candidates = [(a/4, b/4, (4-a-b)/4) for a in range(5) for b in range(5-a)]
    selected = {}
    for name, allowed in {'SelectedTF': (0,1), 'SelectedTM': (0,2), 'SelectedFM': (1,2), 'SelectedTFM': (0,1,2)}.items():
        grid = [w for w in candidates if all(w[i] == 0 for i in range(3) if i not in allowed)]
        scored = []
        for w in grid:
            predictions = [{'DecisionAt': row['Input']['Technical']['DecisionAt'], 'Class': row['Class'],
                            'P': mix([row['Input'][field]['Probabilities'] for field in EXPERTS], w)} for row in calibration]
            scored.append((macro.metrics(predictions, 'P')['LogLoss'], tuple(w)))
        score, winner = min(scored)
        selected[name] = list(winner)
    return dict(Prior=prior, Weights=selected, FittingRows=len(train), FittingDates=len(set(row['Input']['Technical']['DecisionAt'] for row in train)),
                CalibrationRows=len(calibration), CalibrationStart=calibration_start.isoformat(), TestStart=test_start.isoformat(),
                PriorPolicy='InverseAssetsPerDate;OnePseudoDatePerClass', Selection='CalibrationOnly;SimplexStep0.25;LexicographicTieBreak')


def correlation(left, right):
    a, b = sum(left)/len(left), sum(right)/len(right)
    da, db = [v-a for v in left], [v-b for v in right]
    denominator = math.sqrt(sum(v*v for v in da)*sum(v*v for v in db))
    return sum(x*y for x,y in zip(da,db))/denominator if denominator > 1e-15 else None


def pair_diagnostic(rows, left, right):
    dates = collections.defaultdict(list)
    for row in rows:
        p, q, label = row[left], row[right], row['Class']
        a, b = max(range(3), key=p.__getitem__), max(range(3), key=q.__getitem__)
        dates[row['DecisionAt']].append([float(a != b), float(a != label and b == label), float(b != label and a == label),
                                        float(a != label and b != label), -math.log(max(p[label],1e-12)), -math.log(max(q[label],1e-12))])
    values = [[sum(v[i] for v in items)/len(items) for i in range(6)] for _,items in sorted(dates.items())]
    return dict(TopClassDisagreement=sum(v[0] for v in values)/len(values),
                LeftWrongRightCorrect=sum(v[1] for v in values)/len(values), RightWrongLeftCorrect=sum(v[2] for v in values)/len(values),
                BothWrong=sum(v[3] for v in values)/len(values), DateMeanNllCorrelation=correlation([v[4] for v in values],[v[5] for v in values]))


def calibration(rows, field):
    weights = date_weights(rows, lambda row: row['DecisionAt'])
    total = sum(weights)
    output = []
    for c in range(3):
        bins=[]
        for index in range(10):
            selected=[(row,w) for row,w in zip(rows,weights) if min(9,int(row[field][c]*10))==index]
            mass=sum(w for _,w in selected)
            if mass:
                bins.append(dict(Bin=index, DateWeight=mass, MeanProbability=sum(row[field][c]*w for row,w in selected)/mass,
                                 ObservedFrequency=sum((row['Class']==c)*w for row,w in selected)/mass))
        output.append(dict(Class=c, MeanProbability=sum(row[field][c]*w for row,w in zip(rows,weights))/total,
                           ObservedFrequency=sum((row['Class']==c)*w for row,w in zip(rows,weights))/total,
                           OneVsRestEce=sum(item['DateWeight']*abs(item['MeanProbability']-item['ObservedFrequency']) for item in bins)/total, Bins=bins))
    return output


def block_interval(rows, candidate, reference):
    fold_dates=collections.defaultdict(lambda:collections.defaultdict(list))
    for row in rows:
        fold_dates[row['Fold']][row['DecisionAt']].append(math.log(max(1e-12,row[candidate][row['Class']]))-math.log(max(1e-12,row[reference][row['Class']])))
    blocks=[[sum(items)/len(items) for _,items in sorted(dates.items())] for _,dates in sorted(fold_dates.items())]
    rng=random.Random(1919); estimates=[]
    for _ in range(2000):
        sample=[]
        for fold in blocks:
            selected=[]
            while len(selected)<len(fold):
                start=rng.randrange(len(fold));selected.extend(fold[(start+i)%len(fold)] for i in range(63))
            sample.extend(selected[:len(fold)])
        estimates.append(sum(sample)/len(sample))
    estimates.sort()
    return [estimates[49],estimates[1949]]


def group_results(rows, symbols):
    rows=[row for row in rows if row['Symbol'] in symbols]
    if not rows: return None
    models=EXPERTS+('TwoExperts','ThreeExperts','Uniform','FittingPrior','EqualTF','EqualTM','EqualFM','EqualTFM','SelectedTF','SelectedTM','SelectedFM','SelectedTFM','NativeLogisticTF','TechnicalRaw','NativeTrainingPrior')
    metrics={field:macro.metrics(rows,field) for field in models}
    macro_vectors=collections.defaultdict(set)
    for row in rows:macro_vectors[row['DecisionAt']].add(tuple(round(v,12) for v in row['Macro']))
    return dict(Rows=len(rows), Symbols=sorted({row['Symbol'] for row in rows}), Metrics=metrics,
                MacroDistinctVectorsPerDateRange=[min(map(len,macro_vectors.values())),max(map(len,macro_vectors.values()))],
                Pairs={a+'_'+b:pair_diagnostic(rows,a,b) for a,b in itertools.combinations(EXPERTS,2)},
                Calibration={field:calibration(rows,field) for field in EXPERTS+('TwoExperts','ThreeExperts','FittingPrior')},
                ThreeExpertMeanNllImprovement95Interval={reference:block_interval(rows,'ThreeExperts',reference) for reference in ('Uniform','FittingPrior','SelectedTFM','NativeLogisticTF','TwoExperts')},
                PerFold={fold:{field:macro.metrics([row for row in rows if row['Fold']==fold],field) for field in models} for fold in sorted({row['Fold'] for row in rows})})


def coverage(base):
    plan=json.loads((base/'plan.json').read_text())['Request']
    evaluation = {fold['Id'] for fold in plan['Folds'] if not fold.get('IsOofHistoryOnly',False)}
    keys={(row['Symbol'],row['DecisionAt']) for row in json.loads((base/'observations.json').read_text()) if row['Fold'] in evaluation}
    for fold in plan['Folds']:
        if not fold.get('IsOofHistoryOnly',False):
            keys.update((row['Symbol'],row['AsOf']) for row in json.loads((base/('Medium-'+fold['Id'])/'technical-fallbacks.json').read_text()))
    output={}; evidence=[]
    for row in expanded.json_array(base/'feature-snapshots.json'):
        if (row['Symbol'],row['DecisionAt']) not in keys: continue
        entry=output.setdefault(row['Symbol'],dict(RegisteredRows=0,CoveredRows=0,StaleRevenueRows=0,MissingFeatures=collections.Counter()))
        entry['RegisteredRows']+=1
        entry['CoveredRows']+=int(all(value is not None for value in row['Values']))
        entry['StaleRevenueRows']+=int(row['AgesDays'][0]>plan['MaximumFeatureAgeDays'])
        for name,value in zip(row['FeatureNames'],row['Values']):
            if value is None:entry['MissingFeatures'][name]+=1
        evidence.append(dict(Symbol=row['Symbol'],DecisionAt=row['DecisionAt'],MissingFeatures=[name for name,value in zip(row['FeatureNames'],row['Values']) if value is None]))
    return output,evidence


def analyze(base, meta, logistic, universe):
    plan=json.loads((meta/'plan.json').read_text())
    development=set(plan['DevelopmentSymbols']);external=set(plan['ExternalSymbols']);fresh=set(universe['freshExternalSymbols'])
    if development != set(universe['developmentSymbols']) or development & external: raise ValueError('Cohort mismatch')
    observations=json.loads((meta/'observations.json').read_text())
    source_rows={(r['Symbol'],r['DecisionAt'],r['Fold']):r for r in json.loads((base/'observations.json').read_text())}
    technical_selection={}
    logistic_rows={(r['Symbol'],r['DecisionAt'],r['Fold']):r for r in json.loads((logistic/'observations.json').read_text())}
    supports={}; rows=[]
    for fold in sorted({r['Fold'] for r in observations}):
        model=json.loads((meta/fold/'three-expert.model.json').read_text())
        inputs=json.loads((meta/fold/'meta-inputs.json').read_text())
        tests=[r for r in observations if r['Fold']==fold]
        cutoff=min(r['DecisionAt'] for r in tests)
        support=fit_references(inputs,model['CalibrationStart'],cutoff,development)
        if support['FittingRows'] != sum(model['TrainingClassCounts']): raise ValueError('Fitting population mismatch')
        log_model=json.loads((logistic/('Medium-'+fold)/'learned-ensemble.model.json').read_text())
        log_inputs=json.loads((logistic/('Medium-'+fold)/'meta-inputs.json').read_text())
        def identity(t, f, label_at, label):
            return (t['Symbol'],time(t['DecisionAt']),time(label_at),label,tuple(t['Probabilities']),tuple(f['Probabilities']))
        def partition_identity(items, start, logistic_format):
            def parts(row):
                return (row['Technical'],row['Fundamental']) if logistic_format else (row['Input']['Technical'],row['Input']['Fundamental'])
            fitting=set();calibrating=set()
            for row in items:
                t,f=parts(row);value=identity(t,f,row['LabelAvailableAt'],row['Class'])
                if time(t['DecisionAt'])<time(start) and time(row['LabelAvailableAt'])<time(start):fitting.add(value)
                elif time(t['DecisionAt'])>=time(start):calibrating.add(value)
            return fitting,calibrating
        native_partition=partition_identity(log_inputs,log_model['CalibrationStart'],True)
        meta_partition=partition_identity(inputs,model['CalibrationStart'],False)
        support.update(LogisticTrainingRows=log_model['TrainingRows'],LogisticCalibrationRows=log_model['CalibrationRows'],
                       ExactLogisticFittingPopulationMatch=native_partition[0]==meta_partition[0],
                       ExactLogisticCalibrationPopulationMatch=native_partition[1]==meta_partition[1])
        supports[fold]=support
        source_model=json.loads((base/('Medium-'+fold)/'technical.model.json').read_text())
        technical_selection[fold]=dict(source_model['Selection'], FundamentalInverseTemperature=json.loads((base/('Medium-'+fold)/'fundamental.model.json').read_text())['InverseTemperature'], MetaInverseTemperature=model['InverseTemperature'])
        for r in tests:
            if r['TechnicalFundamentalMacro'] is None: continue
            row=dict(r, TwoExperts=r['TechnicalFundamental'],ThreeExperts=r['TechnicalFundamentalMacro'], Uniform=[1/3]*3,FittingPrior=support['Prior'])
            probabilities=[r[field] for field in EXPERTS]
            for name,w in dict(EqualTF=[.5,.5,0],EqualTM=[.5,0,.5],EqualFM=[0,.5,.5],EqualTFM=[1/3]*3,**support['Weights']).items():row[name]=mix(probabilities,w)
            source=source_rows[(r['Symbol'],r['DecisionAt'],r['Fold'])]
            row['TechnicalRaw']=source['TechnicalRaw']
            row['NativeTrainingPrior']=source['Reference']
            row['NativeLogisticTF']=logistic_rows[(r['Symbol'],r['DecisionAt'],r['Fold'])]['Learned']
            rows.append(row)
    groups={'Development':development,'ExternalAll':external,'FreshExternal':fresh,'PreviouslyExaminedExternal':external-fresh}
    sectors=collections.defaultdict(set)
    for issuer in universe['issuers']:sectors[issuer['sector']].add(issuer['symbol'])
    covered,evidence=coverage(base)
    result=dict(Protocol='coverage-complementarity-v1',Retrospective=True,Promoted=False,ReferenceSupport=supports, TechnicalSelection=technical_selection,
                LogisticReferenceTraining='Existing native learned-fusion; all qualified TF OOF; exact fitting/calibration identity comparison reported per fold; same scored test rows',
                Groups={name:group_results(rows,symbols) for name,symbols in groups.items()},
                ExternalSectors={name:group_results(rows,symbols & external) for name,symbols in sectors.items() if symbols & {row['Symbol'] for row in rows if row['Symbol'] in external}},
                FundamentalCoverage=covered,Population='Identical complete T/F/M rows for every model within each group',
                Bootstrap='Descriptive only; circular within fold date blocks63;2000 draws;seed1919;multiple comparisons not adjusted',
                SourceHashes={str(path):hashlib.sha256(path.read_bytes()).hexdigest() for path in [base/'plan.json',meta/'observations.json',logistic/'observations.json']})
    return result,rows,evidence


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    for name in ('base','meta','logistic','universe','output'):parser.add_argument(name,type=Path)
    args=parser.parse_args();args.output.mkdir(exist_ok=False)
    result,rows,evidence=analyze(args.base,args.meta,args.logistic,json.loads(args.universe.read_text()))
    for name,value in [('analysis.json',result),('predictions.json',rows),('coverage-observations.json',evidence)]:
        with (args.output/name).open('x') as handle:json.dump(value,handle,indent=2)
