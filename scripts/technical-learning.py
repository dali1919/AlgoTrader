#!/usr/bin/env python3
"""Bounded development search and independent paired multiclass diagnostics."""
import argparse
import copy
import hashlib
import itertools
import json
import math
import random
import subprocess
from collections import defaultdict
from datetime import datetime, timezone
from pathlib import Path


def load(path):
    return json.loads(Path(path).read_text(encoding="utf-8"))


def identity(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()).hexdigest()


def file_hash(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def save(path, value):
    with Path(path).open("x", encoding="utf-8") as stream:
        json.dump(value, stream, indent=2, allow_nan=False)
        stream.write("\n")


def utc(value):
    parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if parsed.utcoffset() is None or parsed.utcoffset().total_seconds() != 0:
        raise ValueError("Explicit UTC is required")
    return parsed.astimezone(timezone.utc)


def finite(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def enumerate_trials(request, policy):
    if len(request.get("Horizons", [])) != 1:
        raise ValueError("Run one independently budgeted horizon per search")
    if any(policy.get(key, False) for key in ("ClassThresholdSearchAllowed", "SeedSearchAllowed", "TargetSearchAllowed")):
        raise ValueError("This bounded search does not permit target, threshold or seed search")
    algorithm_fields = {
        "LogisticRegression": {"LogisticIterations", "LogisticL1Regularization", "LogisticL2Regularization", "NumberOfThreads"},
        "LightGbm": {"LightGbmIterations", "NumberOfLeaves", "LearningRate", "MinimumExampleCountPerLeaf", "NumberOfThreads"}}
    if not policy.get("FeatureSets") or not policy.get("Algorithms"):
        raise ValueError("Nonempty feature and algorithm grids are required")
    trials = []
    seen = set()
    for feature_name, features in policy["FeatureSets"].items():
        if not features or len(set(features)) != len(features):
            raise ValueError("Distinct nonempty feature selections are required")
        for algorithm, grid in policy["Algorithms"].items():
            if algorithm not in algorithm_fields or not grid or set(grid) - algorithm_fields[algorithm]:
                raise ValueError("Unsupported algorithm or hyperparameter")
            keys = sorted(grid)
            if any(not isinstance(grid[key], list) or not grid[key] for key in keys):
                raise ValueError("Each hyperparameter needs a nonempty declared list")
            for values in itertools.product(*(grid[key] for key in keys)):
                settings = dict(zip(keys, values))
                trial_request = copy.deepcopy(request)
                protocol = trial_request["Horizons"][0]
                if protocol.get("Seed", 1919) != policy.get("Seed", 1919):
                    raise ValueError("The frozen request and search seed must match")
                protocol["Features"] = list(features)
                protocol["Training"] = dict(protocol.get("Training") or {}, **settings)
                trial_request["Algorithms"] = [algorithm]
                trial_request["ForecastAlgorithm"] = algorithm
                trial_request["EvaluationSeries"] = []
                config = {"Algorithm": algorithm, "Features": features, "Training": protocol["Training"]}
                if protocol.get("Selection") is not None:
                    config.update(Selection=protocol["Selection"], Calibration=protocol.get("Calibration"))
                checksum = identity(config)
                if checksum in seen:
                    raise ValueError("Duplicate effective configurations are forbidden")
                seen.add(checksum)
                trials.append({"Id": checksum[:20], "Algorithm": algorithm, "FeatureSet": feature_name,
                               "Settings": settings, "Request": trial_request})
    maximum = policy.get("MaximumUniqueConfigurationsPerHorizon", 20)
    if not isinstance(maximum, int) or isinstance(maximum, bool) or maximum < 1 or len(trials) > maximum:
        raise ValueError("Declared search exceeds its configuration budget")
    if len(trials) != policy.get("DeclaredGridConfigurationsPerHorizon", len(trials)):
        raise ValueError("Grid size differs from the registered configuration count")
    return trials


def select_candidate(records, folds):
    eligible = [record for record in records if record.get("Status") == "Succeeded"
                and sorted(record.get("CompletedFolds", [])) == sorted(folds)
                and record.get("Rows", 0) > 0 and finite(record.get("RelativeLogLoss"))]
    if not eligible:
        raise ValueError("No configuration completed every declared development fold")
    return min(eligible, key=lambda record: (record["RelativeLogLoss"],
               record["Algorithm"] != "LogisticRegression", record["FeatureSet"] != "Core14",
               record["Settings"].get("NumberOfLeaves", 0), record["Settings"].get("LightGbmIterations", 0), record["Id"]))


def run_search(request_path, policy_path, output, executor):
    request, policy = load(request_path), load(policy_path)
    trials = enumerate_trials(request, policy)
    output = Path(output)
    output.mkdir(parents=True, exist_ok=False)
    save(output / "plan.json", {"RecordedAtUtc": datetime.now(timezone.utc).isoformat(),
         "RequestSha256": file_hash(request_path), "PolicySha256": file_hash(policy_path), "Policy": policy,
         "TrialConfigurations": [{key: value for key, value in trial.items() if key != "Request"} for trial in trials],
         "SelectionScope": "RetrospectiveDevelopmentOnly", "PredictiveValidation": "NotEstablished"})
    records = []
    folds = [fold["Id"] for fold in request["Folds"]]
    if not folds or len(set(folds)) != len(folds):
        raise ValueError("Distinct nonempty development folds are required")
    with (output / "trials.jsonl").open("x", encoding="utf-8") as ledger:
        for trial in trials:
            directory = output / trial["Id"]
            request_file = output / (trial["Id"] + ".request.json")
            save(request_file, trial["Request"])
            record = {key: value for key, value in trial.items() if key != "Request"}
            record.update(RequestSha256=file_hash(request_file), Status="Failed", StartedAtUtc=datetime.now(timezone.utc).isoformat())
            print(json.dumps({"Trial": trial["Id"], "State": "Started", "Algorithm": trial["Algorithm"], "FeatureSet": trial["FeatureSet"]}), flush=True)
            try:
                executor(trial["Request"], directory)
                report = load(directory / "report.json")
                results = report["Results"]
                completed = [result["Fold"] for result in results]
                if sorted(completed) != sorted(folds) or any(not isinstance(row["Rows"], int) or row["Rows"] <= 0
                        or not finite(row["LogLoss"]) or not finite(row["BaselineLogLoss"])
                        or row["LogLoss"] < 0 or row["BaselineLogLoss"] < 0 for row in results):
                    raise ValueError("Incomplete or invalid native development report")
                count = sum(row["Rows"] for row in results)
                relative = sum((row["LogLoss"] - row["BaselineLogLoss"]) * row["Rows"] for row in results) / count
                record.update(Status="Succeeded", Rows=count, RelativeLogLoss=relative, CompletedFolds=completed,
                              ReportSha256=file_hash(directory / "report.json"))
            except Exception as error:
                record["Error"] = type(error).__name__ + ": " + str(error)
            record["CompletedAtUtc"] = datetime.now(timezone.utc).isoformat()
            ledger.write(json.dumps(record, allow_nan=False) + "\n")
            ledger.flush()
            records.append(record)
            print(json.dumps({"Trial": trial["Id"], "State": record["Status"], "RelativeLogLoss": record.get("RelativeLogLoss"),
                              "Error": record.get("Error")}), flush=True)
    try:
        selected = select_candidate(records, folds)
        selected_request = next(trial["Request"] for trial in trials if trial["Id"] == selected["Id"])
        save(output / "selected.request.json", selected_request)
        result = {"Status": "DevelopmentCandidateSelected", "Selected": selected,
                  "SelectedRequestSha256": file_hash(output / "selected.request.json")}
    except ValueError:
        result = {"Status": "NoEligibleCandidate", "Selected": None}
    result.update(RecordedAtUtc=datetime.now(timezone.utc).isoformat(), Trials=len(records),
                  FailedTrials=sum(record["Status"] != "Succeeded" for record in records),
                  PredictiveValidation="NotEstablished", ScientificGatePassed=False,
                  ExternalAssetsUsedForSelection=False, AutomaticPromotion=False)
    save(output / "selection.json", result)
    return result


def validate_observations(rows):
    if not rows:
        raise ValueError("Nonempty out-of-sample observations are required")
    first = rows[0]
    classes = len(first["Probabilities"])
    contract = (first["TargetId"], first["Horizon"], first["HorizonSessions"], first["Algorithm"], first["Cohort"])
    if classes < 2:
        raise ValueError("At least two classes are required")
    keys = set()
    for row in rows:
        if (row["TargetId"], row["Horizon"], row["HorizonSessions"], row["Algorithm"], row["Cohort"]) != contract:
            raise ValueError("One target, algorithm and evaluation cohort are required")
        if not isinstance(row["Class"], int) or isinstance(row["Class"], bool) or not 0 <= row["Class"] < classes:
            raise ValueError("A valid integer observed class is required")
        asof = utc(row["AsOf"])
        if utc(row["ModelKnowledgeThrough"]) >= asof or utc(row["LabelEndAt"]) <= asof:
            raise ValueError("Strict out-of-sample decisions and future mature endpoints are required")
        if not row["Symbol"] or not row["ModelId"]:
            raise ValueError("Instrument and artifact identities are required")
        key = (row["Symbol"], asof)
        if key in keys:
            raise ValueError("Duplicated decisions would overweight evidence")
        keys.add(key)
        for field in ("Probabilities", "ReferenceProbabilities"):
            values = row[field]
            if len(values) != classes or any(not finite(value) or not 0 <= value <= 1 for value in values) or abs(sum(values) - 1) > 1e-8:
                raise ValueError("Finite normalized matching multiclass probabilities are required")
        variants = ("RawProbabilities", "CalibratedProbabilities", "PredictionMode")
        if any(row.get(field) is not None for field in variants):
            if any(row.get(field) is None for field in variants) or row["PredictionMode"] not in ("Raw", "Calibrated", "Reference"):
                raise ValueError("Complete native ablations and an explicit prediction mode are required")
            for field in variants[:2]:
                values = row[field]
                if len(values) != classes or any(not finite(value) or not 0 <= value <= 1 for value in values) or abs(sum(values) - 1) > 1e-8:
                    raise ValueError("Finite normalized native ablations are required")
            selected = row[{"Raw": "RawProbabilities", "Calibrated": "CalibratedProbabilities", "Reference": "ReferenceProbabilities"}[row["PredictionMode"]]]
            if any(abs(left - right) > 1e-12 for left, right in zip(row["Probabilities"], selected)):
                raise ValueError("Served probabilities must match their declared prediction mode")
    return sorted(rows, key=lambda row: (utc(row["AsOf"]), row["Symbol"]))


def losses(row):
    label = row["Class"]
    brier = lambda values: sum((value - int(index == label)) ** 2 for index, value in enumerate(values))
    return brier(row["Probabilities"]), brier(row["ReferenceProbabilities"]), -math.log(max(1e-15, row["Probabilities"][label])), -math.log(max(1e-15, row["ReferenceProbabilities"][label]))


def metrics(rows, bins=10):
    values = [losses(row) for row in rows]
    count, classes = len(rows), len(rows[0]["Probabilities"])
    brier, reference, logloss, reference_logloss = (sum(value[index] for value in values) / count for index in range(4))
    confusion = [[0] * classes for _ in range(classes)]
    for row in rows:
        prediction = max(range(classes), key=lambda index: row["Probabilities"][index])
        confusion[row["Class"]][prediction] += 1
    calibration = []
    for label in range(classes):
        for bucket in range(bins):
            selected = [row for row in rows if min(bins - 1, int(row["Probabilities"][label] * bins)) == bucket]
            calibration.append({"Class": label, "Bin": bucket, "Support": len(selected),
                                "MeanProbability": sum(row["Probabilities"][label] for row in selected) / len(selected) if selected else None,
                                "ObservedFrequency": sum(row["Class"] == label for row in selected) / len(selected) if selected else None})
    modes = defaultdict(int)
    calibration_states = defaultdict(int)
    for row in rows:
        modes[row.get("PredictionMode") or "LegacyCalibrated"] += 1
        calibration_states[row.get("CalibrationStatus", "Legacy")] += 1
    return {"Rows": count, "ModelBrier": brier, "ReferenceBrier": reference, "PredictionModeCounts": dict(sorted(modes.items())),
            "CalibrationStatusCounts": dict(sorted(calibration_states.items())),
            "BrierSkill": 1 - brier / reference if reference > 0 else None,
            "LogLoss": logloss, "ReferenceLogLoss": reference_logloss, "ConfusionMatrix": confusion,
            "ClassSupport": [sum(row["Class"] == label for row in rows) for label in range(classes)],
            "CalibrationBins": calibration}


def percentile(values, probability):
    ordered = sorted(values)
    index = (len(ordered) - 1) * probability
    low, high = math.floor(index), math.ceil(index)
    return ordered[low] + (ordered[high] - ordered[low]) * (index - low)


def nonoverlapping_decisions(rows, sessions):
    if not isinstance(sessions, int) or isinstance(sessions, bool) or sessions < 1:
        raise ValueError("A positive observed-session spacing is required")
    rows = validate_observations(rows)
    dates = sorted({utc(row["AsOf"]).date() for row in rows})
    selected = set(dates[::sessions])
    return [row for row in rows if utc(row["AsOf"]).date() in selected]


def evaluate_observations(rows, block_sessions, replicates=2000, seed=1919, confidence=.95, minimum_blocks=8, bins=10):
    if any(not isinstance(value, int) or isinstance(value, bool) for value in (block_sessions, replicates, seed, minimum_blocks, bins)) \
            or block_sessions < 1 or replicates < 100 or minimum_blocks < 2 or bins < 2 or not finite(confidence) or not 0 < confidence < 1:
        raise ValueError("Valid block length, replicate count, seed, confidence and evidence settings are required")
    rows = validate_observations(rows)
    result = metrics(rows, bins)
    result["UnsupportedObservedClasses"] = [index for index, count in enumerate(result["ClassSupport"]) if count == 0]
    groups = defaultdict(list)
    for row in rows:
        groups[utc(row["AsOf"]).date().isoformat()].append(row)
    dates = sorted(groups)
    aggregates = [(sum(losses(row)[0] for row in groups[day]), sum(losses(row)[1] for row in groups[day]), len(groups[day])) for day in dates]
    result.update(TargetId=rows[0]["TargetId"], Horizon=rows[0]["Horizon"], Algorithm=rows[0]["Algorithm"], Cohort=rows[0]["Cohort"],
                  DateGroups=len(dates), BlockSessions=block_sessions, Replicates=replicates, Seed=seed,
                  EffectiveNonoverlappingBlocks=len(dates) // block_sessions, SkillInterval=None, ApproximateOneSidedPValue=None,
                  ScientificGatePassed=False, PredictiveValidation="NotEstablished", EvidenceState="InsufficientEvidence",
                  Method="PairedMovingDateBlocksPreservingAllAssets-v1")
    result["ByAsset"] = {symbol: metrics([row for row in rows if row["Symbol"] == symbol], bins) for symbol in sorted({row["Symbol"] for row in rows})}
    result["ByFold"] = {fold: metrics([row for row in rows if row["Fold"] == fold], bins) for fold in sorted({row["Fold"] for row in rows})}
    if len(dates) // block_sessions < minimum_blocks or result["ReferenceBrier"] <= 0:
        return result
    generator = random.Random(seed)
    skills, centered_differences = [], []
    observed_difference = result["ReferenceBrier"] - result["ModelBrier"]
    for _ in range(replicates):
        indices = []
        while len(indices) < len(dates):
            start = generator.randrange(len(dates) - block_sessions + 1)
            indices.extend(range(start, start + block_sessions))
        sampled = [aggregates[index] for index in indices[:len(dates)]]
        model_sum, baseline_sum, count = (sum(value[index] for value in sampled) for index in range(3))
        if baseline_sum <= 0:
            result["BootstrapBlocker"] = "Some resamples have zero reference loss"
            return result
        skills.append(1 - model_sum / baseline_sum)
        centered_differences.append((baseline_sum - model_sum) / count - observed_difference)
    alpha = 1 - confidence
    result["SkillInterval"] = {"ConfidenceLevel": confidence, "Lower": percentile(skills, alpha / 2), "Upper": percentile(skills, 1 - alpha / 2)}
    result["ApproximateOneSidedPValue"] = (1 + sum(value >= observed_difference for value in centered_differences)) / (replicates + 1)
    result["EvidenceState"] = "RetrospectiveResearchCandidate" if result["SkillInterval"]["Lower"] > 0 else "InsufficientEvidence"
    return result


def evaluate_file(path, policy, output):
    rows = [json.loads(line) for line in Path(path).read_text(encoding="utf-8").splitlines() if line.strip()]
    groups = defaultdict(list)
    for row in rows:
        groups[(row["TargetId"], row["Algorithm"], row["Cohort"])].append(row)
    uncertainty = policy["Uncertainty"]
    results = []
    for key in sorted(groups):
        group = groups[key]
        base = uncertainty["CandidateBlockSessions"][group[0]["Horizon"]]
        for multiplier in uncertainty["SensitivityMultipliers"]:
            results.append(evaluate_observations(group, base * multiplier, uncertainty["Replicates"], uncertainty["Seed"],
                           policy["ProposedPrimaryGate"]["ConfidenceLevel"], uncertainty.get("MinimumNonoverlappingBlocks", 8)))
    if not results:
        raise ValueError("No scored observation groups")
    nonoverlap = [{"TargetId": groups[key][0]["TargetId"], "Algorithm": groups[key][0]["Algorithm"], "Cohort": groups[key][0]["Cohort"],
                   "ObservedSessionSpacing": groups[key][0]["HorizonSessions"],
                   "Metrics": metrics(nonoverlapping_decisions(groups[key], groups[key][0]["HorizonSessions"])),
                   "ScientificGatePassed": False} for key in sorted(groups)]
    variants = []
    for key in sorted(groups):
        group = validate_observations(groups[key])
        if any(row.get("RawProbabilities") is not None for row in group):
            if any(row.get("RawProbabilities") is None for row in group):
                raise ValueError("Ablations must cover every observation in their cohort")
            variants.append({"TargetId": key[0], "Algorithm": key[1], "Cohort": key[2],
                             **{name: metrics([dict(row, Probabilities=row[field], PredictionMode=name) for row in group])
                                for name, field in (("Raw", "RawProbabilities"), ("Calibrated", "CalibratedProbabilities"))}})
    save(output, {"InputSha256": file_hash(path), "PolicySha256": identity(policy), "Results": results, "NonoverlappingDecisionDiagnostics": nonoverlap,
                  "VariantDiagnostics": variants,
                  "PredictiveValidation": "NotEstablished", "ScientificGatePassed": False,
                  "Scope": "DescriptiveRetrospectiveDiagnosticsNotConfirmation",
                  "MultipleComparisons": "No joint success claim; prospective family testing requires its registered cohort"})
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    search = commands.add_parser("search")
    search.add_argument("--preparation", required=True, type=Path)
    search.add_argument("--policy", required=True, type=Path)
    search.add_argument("--output", required=True, type=Path)
    search.add_argument("--runner", nargs="+", required=True, help="Executable and fixed arguments; native flags are appended")
    search.add_argument("--timeout-seconds", type=int, default=3600)
    evaluate = commands.add_parser("evaluate")
    evaluate.add_argument("--observations", type=Path, required=True)
    evaluate.add_argument("--policy", type=Path, required=True)
    evaluate.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.command == "evaluate":
        evaluate_file(args.observations, load(args.policy), args.output)
        return 0
    receipt = load(args.preparation / "input-receipt.json")
    request_path = args.preparation / "request.json"
    if receipt.get("Status") != "ReadyForDeclaredRetrospectiveResearch" or receipt.get("RequestSha256", "").lower() != file_hash(request_path):
        raise ValueError("A ready preparation with a matching exact request hash is required")
    def execute(request, output):
        request_file = output.parent / (output.name + ".request.json")
        with (output.parent / (output.name + ".native.log")).open("x", encoding="utf-8") as log:
            subprocess.run(args.runner + ["--trend-campaign", str(request_file.resolve()), str(output.resolve())],
                           check=True, stdout=log, stderr=subprocess.STDOUT, timeout=args.timeout_seconds)
    result = run_search(request_path, args.policy, args.output, execute)
    print(json.dumps(result, allow_nan=False))
    return 0 if result["Selected"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
