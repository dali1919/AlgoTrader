"""Compose native horizon manifests and publish only after complete native inference."""
import copy
import hashlib
import json
import math
from datetime import datetime, timezone
from pathlib import Path


def load(path):
    return json.loads(Path(path).read_text(encoding="utf-8"))


def save(path, value):
    with Path(path).open("x", encoding="utf-8") as stream:
        json.dump(value, stream, indent=2, allow_nan=False)
        stream.write("\n")


def file_hash(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def instant(value):
    result = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if result.utcoffset() is None or result.utcoffset().total_seconds() != 0:
        raise ValueError("Explicit UTC decisions are required")
    return result.astimezone(timezone.utc)


def compose_modelsets(modelsets):
    horizons, models = [], []
    for modelset in modelsets:
        declared, fitted = modelset.get("Horizons", []), modelset.get("Models", [])
        if not declared or len(declared) != len(fitted):
            raise ValueError("Every source must contain a complete resolved native manifest")
        for protocol in declared:
            matching = [model for model in fitted if model["Protocol"]["Name"] == protocol["Name"]]
            if len(matching) != 1 or matching[0]["Protocol"] != protocol or not matching[0].get("Id"):
                raise ValueError("The manifest must match the exact resolved fitted protocol")
            horizons.append(copy.deepcopy(protocol))
            models.append(copy.deepcopy(matching[0]))
    if not horizons or len({item["Name"] for item in horizons}) != len(horizons) \
            or len({item["HorizonSessions"] for item in horizons}) != len(horizons) \
            or len({item["Id"] for item in models}) != len(models) \
            or len({item.get("Currency", "USD") for item in horizons}) != 1:
        raise ValueError("Distinct horizons/artifacts and a common currency are required")
    order = sorted(range(len(horizons)), key=lambda index: horizons[index]["HorizonSessions"])
    return {"Horizons": [horizons[index] for index in order], "Models": [models[index] for index in order]}


def publish_bundle(manifest_paths, series, output, executor, profile_evidence=None):
    manifest_paths, output = list(map(Path, manifest_paths)), Path(output)
    bundle = compose_modelsets([load(path) for path in manifest_paths])
    if not series or len({item["Symbol"] for item in series}) != len(series):
        raise ValueError("Distinct qualified inference instruments are required")
    available = [set(instant(bar["AvailableAt"]) for bar in item["Bars"] if instant(bar["AvailableAt"]) <= datetime.now(timezone.utc)) for item in series]
    common = set.intersection(*available)
    if not common:
        raise ValueError("A common available observed decision is required")
    decision = max(common).isoformat()
    output.mkdir(parents=True, exist_ok=False)
    candidate = output / "bundle.candidate.json"
    save(candidate, bundle)
    issued = []
    for item in series:
        token = hashlib.sha256(item["Symbol"].encode()).hexdigest()[:20]
        input_path, forecast_path = output / (token + ".series.json"), output / (token + ".forecast.json")
        item = {**item, "Bars": [bar for bar in item["Bars"] if instant(bar["AvailableAt"]) <= instant(decision)]}
        save(input_path, item)
        executor(candidate, input_path, decision, forecast_path)
        forecast = load(forecast_path)
        horizons = forecast.get("Horizons", [])
        if forecast.get("Symbol") != item["Symbol"] or instant(forecast["AsOf"]) != instant(decision) \
                or forecast.get("PredictiveValidation") != "NotEstablished" or len(horizons) != len(bundle["Horizons"]) \
                or {row["ModelId"] for row in horizons} != {model["Id"] for model in bundle["Models"]}:
            raise ValueError("Native inference did not issue every declared horizon at the common decision")
        for protocol, model in zip(bundle["Horizons"], bundle["Models"]):
            matching = [row for row in horizons if row["Horizon"] == protocol["Name"] and row["ModelId"] == model["Id"]]
            if len(matching) != 1 or matching[0]["HorizonSessions"] != protocol["HorizonSessions"]:
                raise ValueError("Native forecast horizon contract differs")
            probabilities = matching[0]["Probabilities"]
            if set(probabilities) != set(protocol["Classes"]) or any(not isinstance(value, (int, float)) or isinstance(value, bool)
                    or not math.isfinite(value) or not 0 <= value <= 1 for value in probabilities.values()) or abs(sum(probabilities.values()) - 1) > 1e-8:
                raise ValueError("Native probabilities must match the declared horizon classes")
        issued.append({"Symbol": item["Symbol"], "File": forecast_path.name, "Sha256": file_hash(forecast_path), "InputSha256": file_hash(input_path)})
    candidate.rename(output / "modelset.json")
    result = {"Status": "CompleteRetrospectiveBundle", "RecordedAtUtc": datetime.now(timezone.utc).isoformat(),
              "AsOf": decision, "Horizons": [{"Name": item["Name"], "Sessions": item["HorizonSessions"], "Classes": item["Classes"]} for item in bundle["Horizons"]],
              "Sources": [{"Path": str(path), "Sha256": file_hash(path)} for path in manifest_paths],
              "ModelsetSha256": file_hash(output / "modelset.json"), "NativeForecasts": issued,
              "Profiles": profile_evidence or [],
              "ScientificGatePassed": False, "PredictiveValidation": "NotEstablished", "ProspectiveForecasts": False}
    save(output / "bundle-evidence.json", result)
    return result
