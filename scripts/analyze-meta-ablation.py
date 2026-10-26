"""Audit pre-test model selection and paired marginal expert contributions."""
import argparse
import datetime as dt
import importlib.util
import json
from pathlib import Path

spec=importlib.util.spec_from_file_location('complementarity',Path(__file__).with_name('analyze-complementarity.py'))
diagnostic=importlib.util.module_from_spec(spec);spec.loader.exec_module(diagnostic)


def flatten(row):
    return dict(row,SelectedCandidate=row['Selected'],**row['Forecasts'])


def verify_selection(proof):
    stamp=lambda key:dt.datetime.fromisoformat(proof[key])
    winner=min(proof['Validation'],key=lambda name:(proof['Validation'][name]['LogLoss'],proof['Validation'][name]['Brier'],name))
    if winner!=proof['Winner'] or not stamp('InnerKnowledgeThrough')<stamp('SelectionStart') or not stamp('SelectionKnowledgeThrough')<stamp('OuterStart'):
        raise ValueError('Selection must use only earlier mature development validation')


def analyze(path):
    original=json.loads((path/'observations.json').read_text());rows=[flatten(row) for row in original]
    source=json.loads((path/'summary.json').read_text())
    replay=json.loads((path/'replay-verification.json').read_text())
    if replay['MaximumProbabilityError']>1e-12 or replay['CheckedRows']!=len(rows):raise ValueError('Native replay is incomplete')
    selections={}
    for fold in sorted({row['Fold'] for row in rows}):
        proof=json.loads((path/fold/'selection.json').read_text());verify_selection(proof)
        if any(row['SelectedCandidate']!=proof['Winner'] for row in rows if row['Fold']==fold):raise ValueError('Outer winner mismatch')
        selections[fold]=proof
    result={}
    for cohort in sorted({row['Cohort'] for row in rows}):
        eligible=[row for row in rows if row['Cohort']==cohort]
        models=sorted(eligible[0]['Forecasts'])
        metrics={name:diagnostic.macro.metrics(eligible,name) for name in models}
        for name,values in metrics.items():
            for metric in ('LogLoss','Brier','Accuracy'):
                if abs(values[metric]-source[cohort][name][metric])>1e-12:raise ValueError('Native metric mismatch')
        contrasts={}
        for profile in ('legacy','small','stump'):
            for pair in ('TF','TM','FM'):
                full=profile+'-TFM';partial=profile+'-'+pair
                contrasts[full+'_vs_'+partial]=dict(MeanNllImprovement=metrics[partial]['LogLoss']-metrics[full]['LogLoss'],
                    Descriptive95BlockInterval=diagnostic.block_interval(eligible,full,partial))
        comparisons={ref:dict(MeanNllImprovement=metrics[ref]['LogLoss']-metrics['Selected']['LogLoss'],
                             Descriptive95BlockInterval=diagnostic.block_interval(eligible,'Selected',ref))
                     for ref in ('NativeTrainingPrior','FittingPrior','Pool-TFM-1.00','OriginalTFM')}
        result[cohort]=dict(Rows=len(eligible),Dates=len({row['DecisionAt'] for row in eligible}),Symbols=sorted({row['Symbol'] for row in eligible}),
                            Metrics=metrics,MarginalExpertContrasts=contrasts,SelectedComparisons=comparisons,
                            PerFold={fold:{name:diagnostic.macro.metrics([row for row in eligible if row['Fold']==fold],name) for name in models}
                                     for fold in sorted({row['Fold'] for row in eligible})})
    legacy_error=max(abs(a-b) for row in rows for a,b in zip(row['legacy-TFM'],row['OriginalTFM']))
    if legacy_error>1e-12:raise ValueError('Unchanged full-feature LightGBM control no longer reproduces the parent')
    return dict(Interpretation='RetrospectiveExploratoryNotIndependentConfirmation',Promoted=False,NativeReplay=replay,
                LegacyFullFeatureMaximumProbabilityDifference=legacy_error,Selections=selections,Cohorts=result,
                Bootstrap='Date-averaged assets;63-session circular within-fold blocks;2000 draws;seed1919;descriptive;unadjusted multiple comparisons')


if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('study',type=Path);parser.add_argument('output',type=Path);args=parser.parse_args()
    result=analyze(args.study)
    with args.output.open('x') as output:json.dump(result,output,indent=2)
