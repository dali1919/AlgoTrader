"""Separate coverage changes from prediction changes on the same held-out observations."""
import argparse
import importlib.util
import json
from pathlib import Path

spec=importlib.util.spec_from_file_location('diagnostic',Path(__file__).with_name('analyze-complementarity.py'))
m=importlib.util.module_from_spec(spec);spec.loader.exec_module(m)


def compare(before, after, symbols):
    key=lambda r:(r['Symbol'],r['DecisionAt'],r['Fold'])
    left={key(r):r for r in before if r['Symbol'] in symbols}
    right={key(r):r for r in after if r['Symbol'] in symbols}
    common=sorted(left.keys() & right.keys())
    if any(left[k]['Class']!=right[k]['Class'] for k in common):raise ValueError('Changed evaluation labels')
    result=dict(BeforeRows=len(left),AfterRows=len(right),CommonRows=len(common),AddedRows=len(right.keys()-left.keys()),RemovedRows=len(left.keys()-right.keys()))
    fields=('Technical','Fundamental','Macro','TwoExperts','ThreeExperts','Uniform','FittingPrior','EqualTFM','SelectedTFM','NativeLogisticTF','TechnicalRaw','NativeTrainingPrior')
    if common:
        result['CommonMetrics']={name:{'Before':m.macro.metrics([left[k] for k in common],name),'After':m.macro.metrics([right[k] for k in common],name)} for name in fields}
        result['TechnicalMaximumDifferenceOnCommonRows']=max(abs(a-b) for k in common for a,b in zip(left[k]['Technical'],right[k]['Technical']))
    return result


if __name__=='__main__':
    p=argparse.ArgumentParser()
    for name in ('before','after','universe','output'):p.add_argument(name,type=Path)
    a=p.parse_args();before=json.loads((a.before/'predictions.json').read_text());after=json.loads((a.after/'predictions.json').read_text());u=json.loads(a.universe.read_text())
    result=dict(Status='RetrospectiveDiagnosticNotIndependentConfirmation',Groups={name:compare(before,after,set(symbols)) for name,symbols in {'Development':u['developmentSymbols'],'ExternalAll':u['externalSymbols'],'FreshExternal':u['freshExternalSymbols']}.items()})
    with a.output.open('x') as f:json.dump(result,f,indent=2)
