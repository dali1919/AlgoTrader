#!/usr/bin/env python3
"""Register selected research artifacts and append hash-chained forecasts/outcomes."""
import argparse
import bisect
import hashlib
import json
import math
import os
import re
from contextlib import contextmanager
from datetime import datetime, timezone
from pathlib import Path


def load(path):
    return json.loads(Path(path).read_text(encoding="utf-8"))


def file_hash(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def identity(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()).hexdigest()


def utc(value):
    parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if parsed.utcoffset() is None or parsed.utcoffset().total_seconds() != 0:
        raise ValueError("Explicit UTC is required")
    return parsed.astimezone(timezone.utc)


def save(path, value):
    with Path(path).open("x", encoding="utf-8") as stream:
        json.dump(value, stream, indent=2, allow_nan=False)
        stream.write("\n")


def register(search, preparation, policy_path, output, source_commit):
    search, preparation, output = map(Path, (search, preparation, output))
    selection = load(search / "selection.json")
    search_plan = load(search / "plan.json")
    receipt = load(preparation / "input-receipt.json")
    selected = selection.get("Selected") or {}
    selected_id = selected.get("Id", "")
    if not re.fullmatch(r"[a-zA-Z0-9-]+", selected_id) or not re.fullmatch(r"[0-9a-fA-F]{40}", source_commit):
        raise ValueError("Safe selected artifact identity and exact source revision are required")
    candidate = search / selected_id
    if selection.get("Status") != "DevelopmentCandidateSelected" or selected.get("Status") != "Succeeded" \
            or selection.get("SelectedRequestSha256") != file_hash(search / "selected.request.json") \
            or selected.get("ReportSha256") != file_hash(candidate / "report.json") \
            or receipt.get("Status") != "ReadyForDeclaredRetrospectiveResearch" \
            or search_plan.get("RequestSha256", "").lower() != receipt.get("RequestSha256", "").lower() \
            or receipt.get("RequestSha256", "").lower() != file_hash(preparation / "request.json"):
        raise ValueError("Intact selected development artifacts and ready qualified inputs are required")
    modelset = load(candidate / "modelset.json")
    models, horizons = modelset["Models"], modelset["Horizons"]
    now = datetime.now(timezone.utc)
    if not models or len(models) != len(horizons) or len({model["Id"] for model in models}) != len(models) \
            or {model["Protocol"]["Name"] for model in models} != {horizon["Name"] for horizon in horizons} \
            or any(not model["Id"] or utc(model["CalibrationKnowledgeThrough"]) >= now for model in models) \
            or any(horizon.get("TargetKind", "AbsoluteNetReturn") != "AbsoluteNetReturn" for horizon in horizons):
        raise ValueError("A complete mature absolute-return model bundle is required")
    targets = {}
    for line in (candidate / "observations.jsonl").read_text(encoding="utf-8").splitlines():
        row = json.loads(line)
        if row["ModelId"] in targets and targets[row["ModelId"]] != row["TargetId"]:
            raise ValueError("A model cannot map to multiple target identities")
        targets[row["ModelId"]] = row["TargetId"]
    if any(model["Id"] not in targets for model in models):
        raise ValueError("Selected model target identities must be present in native observation evidence")
    policy = load(policy_path)
    if policy.get("AutomaticTrading") is not False:
        raise ValueError("This registration supports research forecasts only")
    output.mkdir(parents=True, exist_ok=False)
    save(output / "modelset.json", modelset)
    registration = {"RecordedAtUtc": now.isoformat(), "SourceCommit": source_commit,
                    "ModelIds": [model["Id"] for model in models], "TargetsByModel": targets,
                    "ModelsetSha256": file_hash(output / "modelset.json"), "OriginalModelsetSha256": file_hash(candidate / "modelset.json"),
                    "SelectedRequestSha256": selection["SelectedRequestSha256"], "SelectionSha256": file_hash(search / "selection.json"),
                    "InputReceiptSha256": file_hash(preparation / "input-receipt.json"), "InputDataSha256": receipt["DataSha256"],
                    "ObservationEvidenceSha256": file_hash(candidate / "observations.jsonl"), "Policy": policy, "PolicySha256": file_hash(policy_path),
                    "PredictiveValidation": "NotEstablished", "ScientificGatePassed": False,
                    "ArtifactVerification": "Hash-bound native outputs; native predictor revalidates model integrity on every forecast",
                    "Status": "RegisteredAwaitingFutureForecasts"}
    save(output / "registration.json", registration)
    return registration


def read_journal(directory):
    directory = Path(directory)
    registration = load(directory / "registration.json")
    if file_hash(directory / "modelset.json") != registration["ModelsetSha256"]:
        raise ValueError("Registered model bundle changed")
    previous = file_hash(directory / "registration.json")
    events = []
    path = directory / "events.jsonl"
    if not path.exists():
        return events
    for line in path.read_text(encoding="utf-8").splitlines():
        event = json.loads(line)
        checksum = event["Sha256"]
        unsigned = {key: value for key, value in event.items() if key != "Sha256"}
        if event["PreviousSha256"] != previous or event["Sequence"] != len(events) + 1 or checksum != identity(unsigned):
            raise ValueError("Prospective journal hash chain is invalid")
        previous = checksum
        events.append(event)
    return events


@contextmanager
def journal_lock(directory):
    path = Path(directory) / "journal.lock"
    descriptor = os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    os.close(descriptor)
    try:
        yield
    finally:
        path.unlink()


def append_event(directory, events, kind, payload, now):
    registration = load(Path(directory) / "registration.json")
    previous_time = utc(events[-1]["RecordedAtUtc"]) if events else utc(registration["RecordedAtUtc"])
    if now < previous_time:
        raise ValueError("Journal recording time cannot move backwards")
    event = {"Sequence": len(events) + 1, "RecordedAtUtc": now.isoformat(), "Kind": kind, "Payload": payload,
             "PreviousSha256": events[-1]["Sha256"] if events else file_hash(Path(directory) / "registration.json")}
    event["Sha256"] = identity(event)
    with (Path(directory) / "events.jsonl").open("a", encoding="utf-8") as stream:
        stream.write(json.dumps(event, allow_nan=False) + "\n")
        stream.flush()
        os.fsync(stream.fileno())
    events.append(event)


def qualified_series(path, qualification_path):
    series, receipt = load(path), load(qualification_path)
    if receipt.get("DataSha256", "").lower() != file_hash(path) or receipt.get("CalendarVerified") is not True \
            or receipt.get("PriceConvention") != "SplitAdjustedOHLCNoDividends" \
            or series.get("PriceConvention") != receipt["PriceConvention"] \
            or series.get("Symbol") not in receipt.get("QualifiedSymbols", []) or not receipt.get("QualificationEvidence"):
        raise ValueError("A matching qualified single-instrument OHLC snapshot is required")
    previous = None
    previous_session = None
    for bar in series["Bars"]:
        available = utc(bar["AvailableAt"])
        prices = [bar[field] for field in ("Open", "High", "Low", "Close")]
        if any(not isinstance(value, (int, float)) or isinstance(value, bool) or not math.isfinite(value) or value <= 0 for value in prices) \
                or bar["Low"] > min(bar["Open"], bar["Close"]) or bar["High"] < max(bar["Open"], bar["Close"]) \
                or available.date().isoformat() != bar["Session"] or previous is not None and available <= previous \
                or previous_session is not None and bar["Session"] <= previous_session:
            raise ValueError("Invalid, duplicate or unordered qualified OHLC bars")
        previous = available
        previous_session = bar["Session"]
    return series


def record_forecast(directory, forecast_path, series_path, qualification_path, now=None):
    now = now or datetime.now(timezone.utc)
    directory = Path(directory)
    registration, modelset = load(directory / "registration.json"), load(directory / "modelset.json")
    series = qualified_series(series_path, qualification_path)
    forecast = load(forecast_path)
    decision = utc(forecast["AsOf"])
    if not utc(registration["RecordedAtUtc"]) < decision <= now \
            or (now - decision).total_seconds() > registration["Policy"].get("MaximumForecastRecordingDelaySeconds", 86400) \
            or forecast["Symbol"] != series["Symbol"] or forecast["Currency"] != series.get("Currency", "USD") \
            or forecast["PriceConvention"] != series["PriceConvention"] \
            or not any(utc(bar["AvailableAt"]) == decision for bar in series["Bars"]):
        raise ValueError("A fresh decision strictly after actual registration is required")
    models = {model["Protocol"]["Name"]: model for model in modelset["Models"]}
    horizons = {horizon["Name"]: horizon for horizon in modelset["Horizons"]}
    if len(forecast["Horizons"]) != len(horizons) or {item["Horizon"] for item in forecast["Horizons"]} != set(horizons):
        raise ValueError("Every registered horizon must be issued together")
    for item in forecast["Horizons"]:
        model, protocol = models[item["Horizon"]], horizons[item["Horizon"]]
        classes = protocol.get("Classes") or ["StrongBearish", "Bearish", "Neutral", "Bullish", "StrongBullish"]
        values = item["Probabilities"]
        if item["ModelId"] != model["Id"] or item["TargetId"] != registration["TargetsByModel"][model["Id"]] \
                or item["HorizonSessions"] != protocol["HorizonSessions"] or set(values) != set(classes) \
                or any(not isinstance(value, (int, float)) or isinstance(value, bool) or not math.isfinite(value) or not 0 <= value <= 1 for value in values.values()) \
                or abs(sum(values.values()) - 1) > 1e-8 or decision <= utc(model["CalibrationKnowledgeThrough"]):
            raise ValueError("Forecast probabilities or registered model/target contract differ")
    with journal_lock(directory):
        events = read_journal(directory)
        if any(event["Kind"] == "Forecast" and event["Payload"]["Forecast"]["Symbol"] == forecast["Symbol"]
               and utc(event["Payload"]["Forecast"]["AsOf"]) == decision for event in events):
            raise ValueError("A forecast for this decision was already issued")
        append_event(directory, events, "Forecast", {"Forecast": forecast, "ForecastSha256": file_hash(forecast_path),
                     "InputSnapshotSha256": file_hash(series_path), "QualificationSha256": file_hash(qualification_path),
                     "KnownBarsSha256": identity([bar for bar in series["Bars"] if utc(bar["AvailableAt"]) <= decision])}, now)


def record_outcomes(directory, series_path, qualification_path, now=None):
    now = now or datetime.now(timezone.utc)
    series = qualified_series(series_path, qualification_path)
    protocols = {item["Name"]: item for item in load(Path(directory) / "modelset.json")["Horizons"]}
    bars = series["Bars"]
    with journal_lock(directory):
        events = read_journal(directory)
        completed = {(event["Payload"]["ForecastSequence"], event["Payload"]["Horizon"]) for event in events if event["Kind"] == "Outcome"}
        pending = [event for event in events if event["Kind"] == "Forecast" and event["Payload"]["Forecast"]["Symbol"] == series["Symbol"]]
        count = 0
        for event in pending:
            forecast = event["Payload"]["Forecast"]
            if series.get("Currency", "USD") != forecast["Currency"] or identity([bar for bar in bars if utc(bar["AvailableAt"]) <= utc(forecast["AsOf"])]) != event["Payload"]["KnownBarsSha256"]:
                raise ValueError("Issued forecast input prefix or currency changed; retain and review source revisions separately")
            indices = [index for index, bar in enumerate(bars) if utc(bar["AvailableAt"]) == utc(forecast["AsOf"])]
            if not indices:
                continue
            decision_index = indices[0]
            for item in forecast["Horizons"]:
                key = (event["Sequence"], item["Horizon"])
                protocol = protocols[item["Horizon"]]
                exit_index = decision_index + protocol["HorizonSessions"]
                if key in completed or exit_index >= len(bars) or utc(bars[exit_index]["AvailableAt"]) > now:
                    continue
                target = bars[exit_index]["Close"] / bars[decision_index + 1]["Open"] * (1 - protocol.get("RoundTripCostBps", 20) / 10000) - 1
                classify = bisect.bisect_left if protocol.get("BoundaryRule", "UpperInclusive") == "UpperInclusive" else bisect.bisect_right
                index = classify(protocol["Boundaries"], target)
                classes = protocol.get("Classes") or ["StrongBearish", "Bearish", "Neutral", "Bullish", "StrongBullish"]
                append_event(directory, events, "Outcome", {"ForecastSequence": event["Sequence"], "Horizon": item["Horizon"],
                             "EntrySession": bars[decision_index + 1]["Session"], "ExitSession": bars[exit_index]["Session"],
                             "LabelAvailableAtUtc": bars[exit_index]["AvailableAt"], "ActualReturn": target, "ActualClass": classes[index],
                             "InputSnapshotSha256": file_hash(series_path), "QualificationSha256": file_hash(qualification_path)}, now)
                completed.add(key)
                count += 1
        return count


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    registration = commands.add_parser("register")
    registration.add_argument("--search", type=Path, required=True)
    registration.add_argument("--preparation", type=Path, required=True)
    registration.add_argument("--policy", type=Path, required=True)
    registration.add_argument("--output", type=Path, required=True)
    registration.add_argument("--source-commit", required=True)
    for name in ("record-forecast", "record-outcomes"):
        command = commands.add_parser(name)
        command.add_argument("--registration", type=Path, required=True)
        command.add_argument("--series", type=Path, required=True)
        command.add_argument("--qualification", type=Path, required=True)
        if name == "record-forecast":
            command.add_argument("--forecast", type=Path, required=True)
    args = parser.parse_args()
    if args.command == "register":
        print(json.dumps(register(args.search, args.preparation, args.policy, args.output, args.source_commit)))
    elif args.command == "record-forecast":
        record_forecast(args.registration, args.forecast, args.series, args.qualification)
    else:
        print(json.dumps({"OutcomesAppended": record_outcomes(args.registration, args.series, args.qualification)}))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
