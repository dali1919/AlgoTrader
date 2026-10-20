"""Independent Decimal/price-only directional label, probability and metric replay."""
import argparse
from decimal import Decimal, localcontext
import gzip
import hashlib
import json
import math
from pathlib import Path


def require(condition, message):
    if not condition:
        raise ValueError(message)


def close(actual, expected, message):
    require(math.isfinite(actual) and math.isclose(actual, expected, abs_tol=1e-10, rel_tol=1e-9), message)


def expected_row(levels, dates, index, protocol):
    lookback, trend, horizon = (protocol[key] for key in ("LookbackSessions", "TrendSessions", "HorizonSessions"))
    returns = [math.log(levels[j] / levels[j - 1]) for j in range(index - lookback + 1, index + 1)]
    mean = sum(returns) / len(returns)
    volatility = math.sqrt(sum((value - mean) ** 2 for value in returns) / len(returns))
    momentum = math.log(levels[index] / levels[index - trend])
    band = max(math.log(1 + protocol["MinimumMove"]), protocol["VolatilityMultiplier"] * volatility * math.sqrt(horizon)
               + protocol["TrendMultiplier"] * abs(momentum) * horizon / trend)
    features = [returns[-1], sum(returns[-5:]), volatility, levels[index] / max(levels[index - lookback:index + 1]) - 1,
                momentum, levels[index] / (sum(levels[index - trend + 1:index + 1]) / trend) - 1, band]
    mature = index + horizon < len(levels)
    forward = math.log(levels[index + horizon] / levels[index]) if mature else None
    outcome = (0 if forward < -band else 2 if forward > band else 1) if mature else None
    return dict(AsOf=dates[index], ReferenceLevel=levels[index], LowerLevel=levels[index] * math.exp(-band),
                UpperLevel=levels[index] * math.exp(band), LogHalfWidth=band, Features=features,
                ForwardLogReturn=forward, Outcome=outcome, OutcomeKnownAt=dates[index + horizon] if mature else None)


def probability(model, features):
    classifier = model["Classifier"]
    require(len(features) == len(classifier["Means"]) == len(classifier["Scales"]) == 7, "Wrong feature dimensions")
    require(len(classifier["Weights"]) == 3 and all(len(row) == 8 for row in classifier["Weights"]), "Wrong coefficient dimensions")
    standardized = [(value - mean) / scale for value, mean, scale in zip(features, classifier["Means"], classifier["Scales"])]
    logits = [row[0] + sum(weight * value for weight, value in zip(row[1:], standardized)) for row in classifier["Weights"]]
    require(all(math.isfinite(value) for value in logits), "Nonfinite directional score")
    values = [math.exp(value - max(logits)) for value in logits]
    return [value / sum(values) for value in values]


def verify_metrics(rows, metrics):
    require(len(rows) > 0 and metrics["Count"] == len(rows), "Wrong score inventory")
    for row in rows:
        require(row["Outcome"] in (0, 1, 2), "Missing directional outcome")
        for field in ("Probabilities", "GlobalBaseline", "AssetBaseline"):
            require(len(row[field]) == 3 and all(math.isfinite(value) and 0 <= value <= 1 for value in row[field]), "Invalid probabilities")
            close(sum(row[field]), 1, "Probabilities do not sum to one")
    for key, field in (("Brier", "Probabilities"), ("GlobalBaselineBrier", "GlobalBaseline"), ("AssetBaselineBrier", "AssetBaseline")):
        close(metrics[key], sum(sum((row[field][k] - int(row["Outcome"] == k)) ** 2 for k in range(3)) for row in rows) / len(rows), key)
    close(metrics["LogLoss"], sum(-math.log(max(1e-15, row["Probabilities"][row["Outcome"]])) for row in rows) / len(rows), "Log loss")
    confusion = [[0] * 3 for _ in range(3)]
    for row in rows:
        chosen = max(range(3), key=lambda k: row["Probabilities"][k])
        confusion[row["Outcome"]][chosen] += 1
    require(metrics["ConfusionMatrix"] == confusion, "Confusion matrix differs")
    require(metrics["ClassCounts"] == [sum(row["Outcome"] == k for row in rows) for k in range(3)], "Class inventory differs")
    close(metrics["Accuracy"], sum(confusion[k][k] for k in range(3)) / len(rows), "Accuracy")
    require(len(metrics["Calibration"]) == 30, "Incomplete calibration inventory")
    require({(item["Class"], item["Bin"]) for item in metrics["Calibration"]} == {(k, b) for k in range(3) for b in range(10)}, "Duplicate calibration bins")
    for item in metrics["Calibration"]:
        k, index = item["Class"], item["Bin"]
        selected = [row for row in rows if min(9, int(row["Probabilities"][k] * 10)) == index]
        require(item["Count"] == len(selected), "Calibration count differs")
        if selected:
            close(item["MeanProbability"], sum(row["Probabilities"][k] for row in selected) / len(selected), "Calibration probability")
            close(item["ObservedFrequency"], sum(row["Outcome"] == k for row in selected) / len(selected), "Calibration frequency")
        else:
            require(item["MeanProbability"] is None and item["ObservedFrequency"] is None, "Empty calibration bin differs")


def verify(root, output):
    receipt = json.loads((output / "source.json").read_text())
    inventory = {str(path.relative_to(root)).replace("\\", "/") for folder in ("src", "tools", "scripts", ".github/workflows")
                 for path in (root / folder).rglob("*") if path.is_file() and path.suffix in (".cs", ".csproj", ".py", ".yml")
                 and not any(part in ("bin", "obj", "__pycache__") for part in path.parts)} | {"AlgoTrader.sln"}
    require(set(receipt["Files"]) == inventory, "Executed source inventory is incomplete")
    for name, expected in receipt["Files"].items():
        require(hashlib.sha256((root / name).read_bytes()).hexdigest().upper() == expected, "Executed source changed: " + name)
    policy = json.loads((root / "docs/certification/PRICE_RESEARCH_STABILITY.json").read_text())
    for name, expected in policy["PreservedFilesSha256"].items():
        require(hashlib.sha256((root / name).read_bytes()).hexdigest() == expected, "Approved price reference changed")
    folder = root / "docs/certification/evidence/lot2/scoped-reference-deployment/corpus"
    manifest = json.loads((folder / "manifest.json").read_text())
    decoded = gzip.decompress((folder / "retained-corpus.json.gz").read_bytes())
    require(hashlib.sha256(decoded).hexdigest() == policy["DecodedCorpusSha256"], "Decoded corpus changed")
    corpus = json.loads(decoded)
    plan = json.loads((output / "protocol.json").read_text())
    report = json.loads((output / "report.json").read_text())
    protocol = plan["protocol"]
    require(report["Protocol"] == protocol and report["PredictiveValidation"] == "NotEstablished"
            and report["TemporalMode"] == "HistoricalReconstruction" and plan["InputScope"] == "HistoricalPricesOnly"
            and plan["ClassOrder"] == ["Down", "Stable", "Up"] and plan["ProspectiveValidation"] is False, "Wrong research scope")
    require(plan["compressedHash"] == manifest["CompressedSha256"] and plan["decodedHash"] == manifest["UncompressedSha256"], "Wrong plan anchors")
    rows_by_symbol, session_dates, expected_rows = {}, {}, {}
    raw = [row["Input"] for row in corpus["MarketRows"] if row["Input"]["Provider"] == "TwelveData"]
    mature = 0
    for instrument in corpus["Configuration"]["Instruments"]:
        symbol, identity = instrument["Symbol"], instrument["InstrumentId"]
        dataset = json.loads((output / (symbol + ".directional.json")).read_text())
        require(dataset["Symbol"] == symbol and dataset["InstrumentId"] == identity
                and dataset["SourceSha256"] == manifest["CompressedSha256"].upper(), "Wrong directional dataset source")
        prices = sorted((row for row in raw if row["SourceInstrumentId"] == identity), key=lambda row: row["TimestampUtc"])
        actions = {row["ExSession"]: row for row in corpus["Actions"] if row["InstrumentId"] == identity}
        levels = []
        with localcontext() as context:
            context.prec = 50
            units, initial = Decimal(1), Decimal(str(prices[0]["Close"]))
            for i, price in enumerate(prices):
                value = Decimal(str(price["Close"]))
                if i and price["TimestampUtc"][:10] in actions:
                    action = actions[price["TimestampUtc"][:10]]
                    units *= Decimal(action["SplitRatio"]) + Decimal(action["CashPerOldShare"]) / value
                levels.append(float(units * value / initial * 100))
        dates = [row["TimestampUtc"] for row in prices]
        session_dates[symbol] = dates
        require(len(dataset["Rows"]) == len(prices) - protocol["LookbackSessions"], "Wrong directional inventory")
        rows_by_symbol[symbol] = dataset["Rows"]
        for index, row in enumerate(dataset["Rows"], protocol["LookbackSessions"]):
            expected = expected_row(levels, dates, index, protocol)
            require(row["Symbol"] == symbol, "Row symbol differs")
            for key in ("AsOf", "OutcomeKnownAt", "Outcome"):
                require(row[key] == expected[key], "Directional identity or five-session label differs: " + key)
            for key in ("ReferenceLevel", "LowerLevel", "UpperLevel", "LogHalfWidth"):
                close(row[key], expected[key], key)
            require(len(row["Features"]) == 7, "Wrong feature inventory")
            for actual, value in zip(row["Features"], expected["Features"]):
                close(actual, value, "Price-derived feature differs")
            if expected["Outcome"] is not None:
                close(row["ForwardLogReturn"], expected["ForwardLogReturn"], "Forward return")
                mature += 1
            else:
                require(row["ForwardLogReturn"] is None, "Unmatured tail was labelled")
            expected_rows[(symbol, row["AsOf"])] = expected
    folds = {fold["Id"]: fold for fold in plan["Folds"]}
    models = {model["Id"]: model for model in report["Models"]}
    require(len(models) == len(report["Models"]), "Duplicate model identity")
    require({model["FoldId"] for model in models.values()} | {row.split(":", 1)[0] for row in report["SkippedFolds"]} == set(folds), "Missing folds")
    expected_predictions = set()
    for model in [*models.values(), report["LatestModel"]]:
        latest = model["FoldId"] == "latest"
        start = folds[model["FoldId"]]["TestStart"] if not latest else plan["LatestTrainingStart"]
        training = []
        for symbol in rows_by_symbol:
            before = [date for date in session_dates[symbol] if date < start]
            boundary = before[-protocol["EmbargoSessions"]] if protocol["EmbargoSessions"] else start
            require(model["KnowledgeLimits"][symbol] == boundary, "Training embargo differs")
            training.extend(row for row in rows_by_symbol[symbol] if row["Outcome"] is not None
                            and row["AsOf"] < boundary and row["OutcomeKnownAt"] < boundary)
            if not latest:
                expected_predictions.update((symbol, row["AsOf"], model["Id"]) for row in rows_by_symbol[symbol]
                                            if row["Outcome"] is not None and start <= row["AsOf"] < folds[model["FoldId"]]["TestEnd"]
                                            and row["OutcomeKnownAt"] <= plan["EvaluationCutoff"])
        require(model["TrainingRows"] == len(training), "Training inventory differs")
        counts = [sum(row["Outcome"] == k for row in training) for k in range(3)]
        require(model["ClassCounts"] == counts and min(counts) >= protocol["MinimumClassRows"], "Training classes differ")
        for k in range(3):
            close(model["GlobalBaseline"][k], counts[k] / len(training), "Global prevalence differs")
        for symbol in rows_by_symbol:
            subset = [row for row in training if row["Symbol"] == symbol]
            for k in range(3):
                expected = sum(row["Outcome"] == k for row in subset) / len(subset) if len(subset) >= 50 else counts[k] / len(training)
                close(model["AssetBaselines"][symbol][k], expected, "Asset prevalence differs")
        for j in range(7):
            mean = sum(row["Features"][j] for row in training) / len(training)
            scale = math.sqrt(sum((row["Features"][j] - mean) ** 2 for row in training) / len(training))
            close(model["Classifier"]["Means"][j], mean, "Train-only normalizer mean differs")
            close(model["Classifier"]["Scales"][j], scale if scale >= 1e-10 else 1, "Train-only normalizer scale differs")
        require(model["TrainingCutoff"] == plan["EvaluationCutoff"] if latest else model["TrainingCutoff"] < start, "Wrong training cutoff")
    actual_predictions = set()
    for row in [*report["Predictions"], *report["LatestForecasts"]]:
        key = row["Symbol"], row["AsOf"]
        expected = expected_rows[key]
        latest = row["ModelId"] == report["LatestModel"]["Id"]
        model = report["LatestModel"] if latest else models[row["ModelId"]]
        if latest:
            require(row["Outcome"] is None and row["OutcomeKnownAt"] is None, "Latest forecast contains future outcome")
            require(row["AsOf"] == max(date for date in session_dates[row["Symbol"]] if date <= plan["EvaluationCutoff"]), "Stale latest forecast")
        else:
            identity = (*key, row["ModelId"])
            require(identity not in actual_predictions, "Duplicate prediction")
            actual_predictions.add(identity)
            require(row["Outcome"] == expected["Outcome"] and row["OutcomeKnownAt"] == expected["OutcomeKnownAt"], "Prediction label differs")
        for key in ("ReferenceLevel", "LowerLevel", "UpperLevel", "LogHalfWidth"):
            close(row[key], expected[key], "Prediction bounds differ")
        for field, values in (("Probabilities", probability(model, expected["Features"])), ("GlobalBaseline", model["GlobalBaseline"]),
                              ("AssetBaseline", model["AssetBaselines"].get(row["Symbol"], model["GlobalBaseline"]))):
            require(len(row[field]) == 3, "Wrong probability dimensions")
            for actual, value in zip(row[field], values):
                close(actual, value, "Directional inference differs")
    require(actual_predictions == expected_predictions, "Missing or extra evaluated predictions")
    require(len(report["LatestForecasts"]) == len(rows_by_symbol)
            and {row["Symbol"] for row in report["LatestForecasts"]} == set(rows_by_symbol), "Latest forecast inventory differs")
    verify_metrics(report["Predictions"], report["Metrics"])
    require(set(report["ByAsset"]) == set(rows_by_symbol), "Asset score inventory differs")
    for symbol, metrics in report["ByAsset"].items():
        verify_metrics([row for row in report["Predictions"] if row["Symbol"] == symbol], metrics)
    require(set(report["ByYear"]) == {row["AsOf"][:4] for row in report["Predictions"]}, "Year score inventory differs")
    for year, metrics in report["ByYear"].items():
        verify_metrics([row for row in report["Predictions"] if row["AsOf"][:4] == year], metrics)
    latest = json.loads((output / "latest.json").read_text())
    require(latest["LatestModel"] == report["LatestModel"] and latest["LatestForecasts"] == report["LatestForecasts"], "Latest artifact differs")
    require(latest["ForecastStatus"] == "RetrospectiveReconstructionNotProspectivelyRegistered"
            and latest["GeneratedAtUtc"] >= plan["EvaluationCutoff"] and latest["ClassOrder"] == plan["ClassOrder"], "Unregistered forecast provenance differs")
    return dict(Decision="IndependentDirectionalReplayPassed", LabelsVerified=mature, ModelsVerified=len(models) + 1,
                PredictionsVerified=len(actual_predictions), LatestForecastsVerified=len(report["LatestForecasts"]),
                ReportSha256=hashlib.sha256((output / "report.json").read_bytes()).hexdigest(), PredictiveValidation="NotEstablished")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("."))
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = verify(args.root, args.output)
    (args.output / "independent-replay.json").write_text(json.dumps(result, indent=2) + "\n")
    print(json.dumps(result))
