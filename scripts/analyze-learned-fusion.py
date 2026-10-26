"""Independently recompute learned/grid/technical scores on identical dates."""
import argparse
import collections
import importlib.util
import json
from pathlib import Path

spec = importlib.util.spec_from_file_location("paired", Path(__file__).with_name("analyze-fundamental-study.py"))
paired = importlib.util.module_from_spec(spec)
spec.loader.exec_module(paired)


def analyze(directory):
    rows = json.loads((directory / "observations.json").read_text())
    original = json.loads((directory / "summary.json").read_text())
    if len({(row["Symbol"], row["DecisionAt"], row["TargetId"]) for row in rows}) != len(rows):
        raise ValueError("Duplicate predictions")
    result = []
    groups = collections.defaultdict(list)
    for row in rows:
        groups[(row["Horizon"], row["Cohort"])].append(row)
    for (horizon, cohort), group in sorted(groups.items()):
        values = {name: paired.metrics(group, name) for name in ("Technical", "Fundamental", "Grid", "Learned")}
        matching = next(row for row in original if row["Horizon"] == horizon and row["Cohort"] == cohort)
        for field, scores in values.items():
            for metric, value in scores.items():
                if abs(value - matching[field][metric]) > 1e-10:
                    raise ValueError(f"Native/independent mismatch {field}/{metric}")
        record = {"Horizon": horizon, "Cohort": cohort, "Rows": len(group), "Metrics": values,
                  "Modes": dict(collections.Counter(row["Mode"] for row in group)), "ByAsset": {}, "ByFold": {},
                  "PredictiveValidation": "NotEstablished"}
        for key, field in (("ByAsset", "Symbol"), ("ByFold", "Fold")):
            for name in sorted({row[field] for row in group}):
                subset = [row for row in group if row[field] == name]
                record[key][name] = {value: paired.metrics(subset, value) for value in ("Technical", "Grid", "Learned")}
        mapped = [dict(row, Combined=row["Learned"]) for row in group]
        horizon_sessions = group[0]["HorizonSessions"]
        record["UncertaintyVsTechnical"] = [paired.paired_interval(mapped, horizon_sessions * factor) for factor in (1, 2)]
        result.append(record)
    (directory / "independent-analysis.json").write_text(json.dumps(result, indent=2))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("study", type=Path)
    args = parser.parse_args()
    for row in analyze(args.study):
        print(row["Horizon"], row["Cohort"], row["Rows"], row["Modes"], "independent scores verified")
