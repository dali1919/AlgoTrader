"""Independent paired scoring and dependence-aware descriptive uncertainty.

Retrospective evidence is never upgraded to prospective confirmation. An absent
interval is explicit when a fold contains fewer than four horizon-sized blocks.
"""
import argparse
import collections
import json
import math
from pathlib import Path
import random
import statistics


def scores(probabilities, label):
    if len(probabilities) < 2 or not 0 <= label < len(probabilities):
        raise ValueError("Invalid ordered class schema")
    if any(not math.isfinite(value) or value < 0 or value > 1 for value in probabilities) or abs(sum(probabilities) - 1) > 1e-9:
        raise ValueError("Invalid probability distribution")
    return -math.log(max(1e-12, probabilities[label])), sum((value - (index == label)) ** 2 for index, value in enumerate(probabilities))


def metrics(rows, field):
    dates = collections.defaultdict(list)
    for row in rows:
        dates[row["DecisionAt"]].append(scores(row[field], row["Class"]))
    return {"LogLoss": statistics.mean(statistics.mean(value[0] for value in day) for day in dates.values()),
            "Brier": statistics.mean(statistics.mean(value[1] for value in day) for day in dates.values())}


def paired_interval(rows, block, replicates=2000):
    folds = collections.defaultdict(lambda: collections.defaultdict(list))
    for row in rows:
        combined = scores(row["Combined"], row["Class"])[0]
        technical = scores(row["Technical"], row["Class"])[0]
        folds[row["Fold"]][row["DecisionAt"]].append(combined - technical)
    values = [[statistics.mean(dates[date]) for date in sorted(dates)] for dates in folds.values()]
    blocks = [len(fold) // block for fold in values]
    if any(count < 4 for count in blocks) or sum(blocks) < 8:
        return {"BlockSessions": block, "Interval95": None, "Reason": "InsufficientIndependentBlocks", "BlocksPerFold": blocks}
    rng = random.Random(1919)
    samples = []
    for _ in range(replicates):
        resampled = []
        for fold in values:
            sample = []
            while len(sample) < len(fold):
                start = rng.randrange(len(fold))
                sample.extend(fold[(start + index) % len(fold)] for index in range(block))
            resampled.extend(sample[:len(fold)])
        samples.append(statistics.mean(resampled))
    samples.sort()
    return {"BlockSessions": block, "Interval95": [samples[int(0.025 * (replicates - 1))], samples[int(0.975 * (replicates - 1))]],
            "Reason": "DescriptiveConditionalOnFittedModelsNotMultiplicityAdjusted", "BlocksPerFold": blocks}


def analyze(directory):
    rows = json.loads((directory / "observations.json").read_text())
    identities = [(row["Symbol"], row["DecisionAt"], row["TargetId"]) for row in rows]
    if len(set(identities)) != len(identities):
        raise ValueError("Duplicate paired forecasts")
    groups = collections.defaultdict(list)
    for row in rows:
        groups[(row["Horizon"], row["Cohort"])].append(row)
    request = json.loads((directory / "plan.json").read_text())["Request"]
    horizons = {item["Name"]: item["HorizonSessions"] for item in request["Horizons"]}
    result = []
    for (horizon, cohort), group in sorted(groups.items()):
        record = {"Horizon": horizon, "Cohort": cohort, "Rows": len(group), "Dates": len({row["DecisionAt"] for row in group}),
                  "Scores": {field: metrics(group, field) for field in ("Reference", "TechnicalRaw", "Technical", "FundamentalRaw", "Fundamental", "Combined")},
                  "ByAsset": {}, "ByFold": {}, "Uncertainty": [paired_interval(group, horizons[horizon] * factor) for factor in (1, 2)],
                  "PredictiveValidation": "NotEstablished"}
        for key, field in (("ByAsset", "Symbol"), ("ByFold", "Fold")):
            for name in sorted({row[field] for row in group}):
                subset = [row for row in group if row[field] == name]
                technical, combined = metrics(subset, "Technical"), metrics(subset, "Combined")
                record[key][name] = {"Rows": len(subset), "Technical": technical, "Combined": combined,
                                     "LogLossGain": 1 - combined["LogLoss"] / technical["LogLoss"],
                                     "BrierGain": 1 - combined["Brier"] / technical["Brier"]}
        record["TechnicalWeightCounts"] = dict(collections.Counter(str(row["TechnicalWeight"]) for row in group))
        result.append(record)
    original = json.loads((directory / "summary.json").read_text())
    for record in result:
        matching = next(row for row in original if row["Horizon"] == record["Horizon"] and row["Cohort"] == record["Cohort"])
        for field, values in record["Scores"].items():
            for metric, value in values.items():
                if abs(value - matching[field][metric]) > 1e-10:
                    raise ValueError(f"Independent scoring mismatch: {field}/{metric}")
    (directory / "independent-analysis.json").write_text(json.dumps(result, indent=2))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("study", type=Path)
    arguments = parser.parse_args()
    for row in analyze(arguments.study):
        print(row["Horizon"], row["Cohort"], row["Rows"], "independent scores verified", row["Uncertainty"])
