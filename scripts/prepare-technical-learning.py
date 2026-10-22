#!/usr/bin/env python3
"""Prepare existing multiclass campaigns from explicitly qualified offline OHLC files."""
import argparse
import bisect
import csv
import hashlib
import json
import math
from datetime import date, datetime, timezone
from pathlib import Path

DEFAULT_CLASSES = ["StrongBearish", "Bearish", "Neutral", "Bullish", "StrongBullish"]
PRICE_CONVENTION = "SplitAdjustedOHLCNoDividends"


def file_hash(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()


def instant(value):
    parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if parsed.utcoffset() is None or parsed.utcoffset().total_seconds() != 0:
        raise ValueError("Explicit UTC timestamps are required")
    return parsed.astimezone(timezone.utc)


def finite(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def read_bars(series, cutoff, blockers):
    symbol = series.get("Symbol", "<missing>")
    if series.get("PriceConvention") != PRICE_CONVENTION:
        blockers.append(symbol + ": PriceConvention is not qualified split-adjusted OHLC")
    bars = []
    previous = None
    for raw in series.get("Bars", []):
        try:
            available = instant(raw["AvailableAt"])
            if available > cutoff:
                continue
            session = date.fromisoformat(raw["Session"])
            prices = [raw[field] for field in ("Open", "High", "Low", "Close")]
            if any(not finite(value) or value <= 0 for value in prices):
                raise ValueError("finite positive OHLC are required")
            if raw["Low"] > min(raw["Open"], raw["Close"]) or raw["High"] < max(raw["Open"], raw["Close"]):
                raise ValueError("incoherent OHLC")
            if available.date() != session or previous is not None and (session <= previous[0] or available <= previous[1]):
                raise ValueError("duplicated, unordered or date-incompatible observations")
            if raw.get("VolumeQualified") and (not finite(raw.get("Volume")) or raw["Volume"] < 0):
                raise ValueError("qualified volume must be finite and nonnegative")
            bars.append((available, raw))
            previous = (session, available)
        except (KeyError, ValueError, TypeError) as error:
            blockers.append(symbol + ": OHLC integrity: " + str(error))
    if len(bars) < 220:
        blockers.append(symbol + ": fewer than 220 available OHLC bars")
    return bars


def audit_campaign(template, series, symbols, minimum_training_years=5):
    blockers = []
    result = {"Ready": False, "PredictiveValidation": "NotEstablished", "Blockers": blockers, "Assets": [], "Folds": [], "NativeFeatureValidationPerformed": False}
    try:
        cutoff = instant(template["EvaluationCutoff"])
        if cutoff > datetime.now(timezone.utc):
            raise ValueError("Evaluation cutoff must not be in the future")
        if not finite(minimum_training_years) or minimum_training_years < 0:
            raise ValueError("Minimum training history must be nonnegative")
        if not symbols or len(set(symbols)) != len(symbols):
            raise ValueError("A distinct nonempty training universe is required")
        if not isinstance(series, list) or any(not isinstance(item, dict) for item in series):
            raise ValueError("Input must be an array of TechnicalMlSeries objects")
        found = {}
        for item in series:
            symbol = item.get("Symbol")
            if not isinstance(symbol, str) or not symbol or symbol in found:
                raise ValueError("Unique nonempty instrument symbols are required")
            found[symbol] = item
        selected = {}
        for symbol in symbols:
            if symbol not in found:
                blockers.append(symbol + ": required training asset is missing")
                continue
            bars = read_bars(found[symbol], cutoff, blockers)
            selected[symbol] = bars
            result["Assets"].append({"Symbol": symbol, "AvailableBars": len(bars),
                                     "FirstDecision": bars[219][0].isoformat() if len(bars) >= 220 else None})
        horizons = template.get("Horizons", [])
        if not horizons:
            raise ValueError("A nonempty horizon configuration is required")
        folds = template.get("Folds", [])
        if not folds:
            blockers.append("No declared folds: campaign remains a preparation template")
        parsed_folds = []
        for fold in folds:
            calibration, test, end = (instant(fold[key]) for key in ("CalibrationStart", "TestStart", "TestEnd"))
            if not calibration < test < end:
                blockers.append("Fold " + fold["Id"] + ": invalid chronological boundaries")
            if end > cutoff:
                blockers.append("Fold " + fold["Id"] + ": test end exceeds evaluation cutoff")
            if not fold.get("Id") or any(not (character.isascii() and (character.isalnum() or character == "-")) for character in fold["Id"]):
                raise ValueError("Safe fold IDs are required")
            parsed_folds.append((fold["Id"], calibration, test, end))
        ordered = sorted(parsed_folds, key=lambda row: row[2])
        if len({row[0] for row in ordered}) != len(ordered) or any(left[3] > right[2] for left, right in zip(ordered, ordered[1:])):
            blockers.append("Duplicate folds or overlapping test windows")
        if len({item.get("Name") for item in horizons}) != len(horizons):
            blockers.append("Duplicate horizon names")
        for protocol in horizons:
            name, horizon = protocol["Name"], protocol["HorizonSessions"]
            boundaries = protocol["Boundaries"]
            classes = protocol.get("Classes") or DEFAULT_CLASSES
            minimum = protocol.get("MinimumClassSupport", 10)
            cost = protocol.get("RoundTripCostBps", 20)
            if protocol.get("TargetKind", "AbsoluteNetReturn") != "AbsoluteNetReturn":
                raise ValueError("This preparation recipe audits absolute targets only; relative research requires its separate endpoint audit")
            if not isinstance(horizon, int) or isinstance(horizon, bool) or horizon < 1:
                raise ValueError("Positive session horizons are required")
            if len(classes) < 2 or len(set(classes)) != len(classes) or len(boundaries) != len(classes) - 1:
                raise ValueError("Unique classes and one fewer boundary are required")
            if any(not finite(value) for value in boundaries) or any(left >= right for left, right in zip(boundaries, boundaries[1:])) or boundaries[0] <= -1:
                raise ValueError("Strictly ordered finite absolute-return boundaries above -1 are required")
            if not isinstance(minimum, int) or minimum < 1 or not finite(cost) or not 0 <= cost < 10000:
                raise ValueError("Valid declared costs and minimum class support are required")
            rule = protocol.get("BoundaryRule", "UpperInclusive")
            if rule not in ("UpperInclusive", "LowerInclusive"):
                raise ValueError("Unknown boundary convention")
            classify = bisect.bisect_left if rule == "UpperInclusive" else bisect.bisect_right
            rows = []
            for symbol, bars in selected.items():
                if found[symbol].get("Currency") != protocol.get("Currency", "USD"):
                    blockers.append(symbol + ": currency differs from horizon " + name)
                for index in range(219, len(bars) - horizon):
                    target = bars[index + horizon][1]["Close"] / bars[index + 1][1]["Open"] * (1 - cost / 10000) - 1
                    if not math.isfinite(target):
                        raise ValueError("Nonfinite forward return")
                    rows.append((symbol, bars[index][0], bars[index + horizon][0], classify(boundaries, target)))
            for identifier, calibration, test, end in ordered:
                train = [row for row in rows if row[1] < calibration and row[2] < calibration]
                calibrate = [row for row in rows if calibration <= row[1] < test and row[2] < test]
                evaluate = [row for row in rows if test <= row[1] < end and row[2] <= cutoff]
                counts = lambda partition: [sum(row[3] == label for row in partition) for label in range(len(classes))]
                detail = {"Horizon": name, "Fold": identifier, "TrainRows": len(train), "CalibrationRows": len(calibrate),
                          "TestRows": len(evaluate), "TrainClasses": counts(train), "CalibrationClasses": counts(calibrate),
                          "TestClasses": counts(evaluate), "TrainingKnowledgeThrough": max((row[2].isoformat() for row in train), default=None),
                          "CalibrationKnowledgeThrough": max((row[2].isoformat() for row in calibrate), default=None),
                          "TestKnowledgeThrough": max((row[2].isoformat() for row in evaluate), default=None)}
                result["Folds"].append(detail)
                if not train or not calibrate or not evaluate:
                    blockers.append(name + "/" + identifier + ": empty mature partition")
                if any(count < minimum for count in detail["TrainClasses"] + detail["CalibrationClasses"]):
                    blockers.append(name + "/" + identifier + ": class support below declared minimum")
                for symbol in symbols:
                    dates = [row[1] for row in train if row[0] == symbol]
                    years = (max(dates) - min(dates)).total_seconds() / (365.2425 * 86400) if dates else 0
                    if years < minimum_training_years:
                        blockers.append(name + "/" + identifier + "/" + symbol + ": insufficient purged training history")
    except (KeyError, ValueError, TypeError, OverflowError, ZeroDivisionError) as error:
        blockers.append("Invalid preparation input: " + str(error))
    result["Blockers"] = list(dict.fromkeys(blockers))
    result["Ready"] = not result["Blockers"]
    return result


def prepare(data_path, template_path, qualification_path, output, symbols, minimum_training_years=5):
    data_path, template_path, qualification_path, output = map(Path, (data_path, template_path, qualification_path, output))
    if output.exists():
        raise FileExistsError("A new output directory is required")
    series = json.loads(data_path.read_text(encoding="utf-8"))
    template = json.loads(template_path.read_text(encoding="utf-8"))
    qualification = json.loads(qualification_path.read_text(encoding="utf-8"))
    checksum = file_hash(data_path)
    if (qualification.get("DataSha256", "").upper() != checksum
            or qualification.get("PriceConvention") != PRICE_CONVENTION
            or qualification.get("CalendarVerified") is not True
            or not set(symbols).issubset(qualification.get("QualifiedSymbols", []))
            or not qualification.get("QualificationEvidence")):
        raise ValueError("A matching input-bound OHLC/calendar qualification receipt is required")
    report = audit_campaign(template, series, symbols, minimum_training_years)
    output.mkdir(parents=True, exist_ok=False)
    def save(name, value):
        with (output / name).open("x", encoding="utf-8") as stream:
            json.dump(value, stream, indent=2, allow_nan=False)
            stream.write("\n")
    save("audit.json", report)
    receipt = {"DataSha256": checksum, "TemplateSha256": file_hash(template_path),
                               "QualificationSha256": file_hash(qualification_path), "Qualification": qualification,
                               "MinimumPurgedTrainingYears": minimum_training_years, "TrainingSymbols": symbols,
                               "PreparedAtUtc": datetime.now(timezone.utc).isoformat(),
                               "Status": "ReadyForDeclaredRetrospectiveResearch" if report["Ready"] else "Blocked",
                               "PredictiveValidation": "NotEstablished", "RequestSha256": None}
    with (output / "class-support.csv").open("x", newline="", encoding="utf-8") as stream:
        writer = csv.writer(stream)
        writer.writerow(["Horizon", "Fold", "Partition", "ClassIndex", "Rows"])
        for fold in report["Folds"]:
            for partition in ("Train", "Calibration", "Test"):
                for index, count in enumerate(fold[partition + "Classes"]):
                    writer.writerow([fold["Horizon"], fold["Fold"], partition, index, count])
    if report["Ready"]:
        template["DatasetVersion"] = "qualified-ohlc-sha256-" + checksum.lower()
        template["Series"] = [item for symbol in symbols for item in series if item["Symbol"] == symbol]
        template["EvaluationSeries"] = []
        save("request.json", template)
        receipt["RequestSha256"] = file_hash(output / "request.json")
    save("input-receipt.json", receipt)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", required=True, type=Path)
    parser.add_argument("--template", required=True, type=Path)
    parser.add_argument("--qualification", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--symbols", nargs="+", required=True)
    parser.add_argument("--minimum-training-years", type=float, default=5)
    args = parser.parse_args()
    report = prepare(args.data, args.template, args.qualification, args.output, args.symbols, args.minimum_training_years)
    print(json.dumps({"Ready": report["Ready"], "Blockers": report["Blockers"], "PredictiveValidation": "NotEstablished"}))
    return 0 if report["Ready"] else 2


if __name__ == "__main__":
    raise SystemExit(main())

