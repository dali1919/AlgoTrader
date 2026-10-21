#!/usr/bin/env python3
"""Execute the fixed retained-input pilot, retaining every financial blocker."""
import argparse
import importlib.util
import json
import math
import subprocess
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def module(name, filename):
    specification = importlib.util.spec_from_file_location(name, ROOT / "scripts" / filename)
    result = importlib.util.module_from_spec(specification)
    specification.loader.exec_module(result)
    return result


def validate_execution_policy(policy):
    timeout = policy.get("NativeTrialTimeoutSeconds")
    recipes = policy.get("Recipes", [])
    if not isinstance(timeout, int) or isinstance(timeout, bool) or timeout < 1 or not recipes:
        raise ValueError("A positive native timeout and nonempty execution recipes are required")
    names = set()
    for recipe in recipes:
        name, template, years = recipe.get("Name", ""), recipe.get("Template", ""), recipe.get("MinimumPurgedTrainingYears")
        if not name or any(not (character.isascii() and (character.isalnum() or character in "-._")) for character in name) \
                or name in (".", "..") or name in names or Path(template).name != template or not template.endswith(".json") \
                or not isinstance(years, (int, float)) or isinstance(years, bool) or not math.isfinite(years) or years < 0:
            raise ValueError("Safe unique recipes, local template filenames and explicit history requirements are required")
        names.add(name)
    return recipes


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--corpus", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--runner", nargs="+", required=True)
    parser.add_argument("--execution-policy", type=Path, default=ROOT / "research/technical-learning/execution-policy.json")
    args = parser.parse_args()
    execution_policy = json.loads(args.execution_policy.read_text(encoding="utf-8"))
    recipes = validate_execution_policy(execution_policy)
    policy_root = ROOT / "research/technical-learning"
    scope = json.loads((policy_root / "scope.json").read_text(encoding="utf-8"))
    audit_symbols = list(dict.fromkeys(scope["TrainingSymbols"] + scope["ExternalAssetHoldouts"]
                         + scope.get("DeferredStockSymbols", []) + scope.get("ExcludedInitialPilotSymbols", [])))
    args.output.mkdir(parents=True, exist_ok=False)
    subprocess.run(["python3", str(ROOT / "scripts/qualify-technical-ohlc.py"), "--corpus", str(args.corpus.resolve()),
                    "--output", str((args.output / "qualification").resolve()), "--symbols",
                    *audit_symbols], check=True)
    prepare = module("learning_preparation", "prepare-technical-learning.py")
    execution = module("learning_execution", "technical-learning.py")
    data_path = args.output / "qualification/series.json"
    qualification_path = args.output / "qualification/qualification.json"
    qualification = execution.load(qualification_path)
    summary = {"RecordedAtUtc": datetime.now(timezone.utc).isoformat(), "PredictiveValidation": "NotEstablished",
               "QualifiedSymbols": qualification["QualifiedSymbols"], "Campaigns": [], "ProspectiveStatus": "NotActivated"}
    execution.save(args.output / "execution-policy.json", execution_policy)
    for specification in recipes:
        recipe, minimum_years = specification["Name"], specification["MinimumPurgedTrainingYears"]
        directory = args.output / recipe
        directory.mkdir()
        template = policy_root / specification["Template"]
        detail = {"Recipe": recipe, "Status": "BlockedInputs", "Blockers": []}
        summary["Campaigns"].append(detail)
        try:
            audit = prepare.prepare(data_path, template, qualification_path, directory / "preparation",
                                    scope["TrainingSymbols"], minimum_years)
            if not audit["Ready"]:
                detail["Blockers"] = audit["Blockers"]
                continue
            def execute(request, output):
                request_file = output.parent / (output.name + ".request.json")
                with (output.parent / (output.name + ".native.log")).open("x", encoding="utf-8") as log:
                    subprocess.run(args.runner + ["--trend-campaign", str(request_file.resolve()), str(output.resolve())],
                                   check=True, stdout=log, stderr=subprocess.STDOUT, timeout=execution_policy["NativeTrialTimeoutSeconds"])
            result = execution.run_search(directory / "preparation/request.json", policy_root / "selection-policy.json",
                                          directory / "search", execute)
            detail["Status"] = result["Status"]
            if result["Selected"]:
                selected = directory / "search" / result["Selected"]["Id"]
                execution.evaluate_file(selected / "observations.jsonl", execution.load(policy_root / "acceptance-policy.json"), directory / "development-uncertainty.json")
                request = execution.load(directory / "search/selected.request.json")
                qualified_series = execution.load(data_path)
                external = [item for symbol in scope["ExternalAssetHoldouts"] for item in qualified_series if item["Symbol"] == symbol]
                if len(external) != len(scope["ExternalAssetHoldouts"]):
                    detail["ExternalAssetStatus"] = "BlockedQualification"
                else:
                    request["EvaluationSeries"] = external
                    execution.save(directory / "external.request.json", request)
                    with (directory / "external.native.log").open("x", encoding="utf-8") as log:
                        subprocess.run(args.runner + ["--trend-campaign", str((directory / "external.request.json").resolve()),
                                       str((directory / "external").resolve())], check=True, stdout=log, stderr=subprocess.STDOUT, timeout=execution_policy["NativeTrialTimeoutSeconds"])
                    execution.evaluate_file(directory / "external/observations.jsonl", execution.load(policy_root / "acceptance-policy.json"), directory / "external-uncertainty.json")
                    detail["ExternalAssetStatus"] = "ScoredAfterConfigurationSelectionWithoutExternalTraining"
        except (ValueError, OSError, subprocess.SubprocessError) as error:
            detail["Status"] = "BlockedInputsOrExecution"
            detail["Blockers"].append(type(error).__name__ + ": " + str(error))
    summary["CompletedAtUtc"] = datetime.now(timezone.utc).isoformat()
    execution.save(args.output / "summary.json", summary)
    print(json.dumps(summary, allow_nan=False))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
