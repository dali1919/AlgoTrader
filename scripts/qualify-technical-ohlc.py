#!/usr/bin/env python3
"""Qualify split-only OHLC from the fixed retained native/Yahoo research corpus."""
import argparse
import gzip
import hashlib
import json
from datetime import date, datetime, timezone
from decimal import Decimal
from pathlib import Path
from zoneinfo import ZoneInfo

COMPRESSED_SHA256 = "5d2b60f5c9bf1df38532240ee6d3b72cd1adb69ac3652f34cdf5d623fce27e39"
DECODED_SHA256 = "b409340c6cc26c8532b4149912b3497e485e20eef9444c6f1c250f56f27ee34a"


def number(value):
    if isinstance(value, bool):
        raise ValueError("Boolean is not a market price")
    result = Decimal(str(value))
    if not result.is_finite() or result <= 0:
        raise ValueError("Finite positive values are required")
    return result


def qualify_document(corpus, symbols, absolute="0.01", relative="0.0001"):
    package = json.loads(corpus["PriceReferencePackageText"])
    first, last = package["From"], package["To"]
    tolerance_absolute, tolerance_relative = Decimal(absolute), Decimal(relative)
    if tolerance_absolute < 0 or tolerance_relative < 0 or not tolerance_absolute.is_finite() or not tolerance_relative.is_finite():
        raise ValueError("Finite nonnegative fixed financial tolerances are required")
    if not symbols or len(set(symbols)) != len(symbols):
        raise ValueError("Distinct nonempty instrument scope is required")
    if corpus["Calendar"]["CalendarId"] != "US_EQUITY":
        raise ValueError("This retained recipe requires the reviewed US ETF calendar")
    calendar = {}
    for item in corpus["Calendar"]["Days"]:
        if first <= item["Date"] <= last and item.get("CloseUtc"):
            if item["Date"] in calendar or datetime.fromisoformat(item["CloseUtc"].replace("Z", "+00:00")).date().isoformat() != item["Date"]:
                raise ValueError("Duplicate or incoherent retained calendar sessions")
            calendar[item["Date"]] = item["CloseUtc"]
    if not calendar:
        raise ValueError("A retained open-session inventory is required")
    report = {"Rule": "RetainedNativeYahooFullOhlcSplitOnly-v1", "QualifiedSymbols": [], "Assets": [],
              "TemporalMode": "HistoricalReconstruction", "HistoricalAsKnownCertified": False,
              "PriceConvention": "SplitAdjustedOHLCNoDividends", "VolumeQualified": False,
              "AvailabilityRule": "RetainedCalendarSessionCloseForRetrospectiveSimulation",
              "AbsoluteTolerance": str(tolerance_absolute), "RelativeTolerance": str(tolerance_relative),
              "CalendarSha256": hashlib.sha256(json.dumps(corpus["Calendar"], sort_keys=True).encode()).hexdigest(),
              "PredictiveValidation": "NotEstablished"}
    series = []
    for symbol in symbols:
        detail = {"Symbol": symbol, "Blockers": [], "ComparedSessions": 0, "ComparedPriceFields": 0, "MismatchExamples": []}
        report["Assets"].append(detail)
        try:
            instruments = [item for item in corpus["Configuration"]["Instruments"] if item["Symbol"] == symbol]
            if len(instruments) != 1:
                raise ValueError("Missing or ambiguous retained instrument identity")
            instrument_id = instruments[0]["InstrumentId"]
            sources = [item for item in package["Sources"] if item["Symbol"] == symbol and item["InstrumentId"] == instrument_id and item["Currency"] == "USD"]
            if len(sources) != 1:
                raise ValueError("Missing or ambiguous hash-bound Yahoo source")
            captures = [item for item in corpus["YahooCaptures"] if item["Sha256"] == sources[0]["CaptureSha256"]]
            if len(captures) != 1 or hashlib.sha256(captures[0]["RawText"].encode()).hexdigest().lower() != captures[0]["Sha256"].lower():
                raise ValueError("Retained Yahoo capture checksum mismatch")
            chart = json.loads(captures[0]["RawText"])["chart"]
            if chart.get("error") is not None or len(chart["result"]) != 1:
                raise ValueError("One successful retained Yahoo chart is required")
            chart = chart["result"][0]
            meta = chart["meta"]
            if meta["symbol"] != symbol or meta["currency"] != "USD" or meta["exchangeTimezoneName"] != "America/New_York" or meta.get("dataGranularity") != "1d":
                raise ValueError("Yahoo identity, currency, timezone or granularity mismatch")
            zone = ZoneInfo("America/New_York")
            quote = chart["indicators"]["quote"][0]
            fields = ("Open", "High", "Low", "Close")
            if any(len(quote[field.lower()]) != len(chart["timestamp"]) for field in fields):
                raise ValueError("Yahoo OHLC arrays are misaligned")
            splits = {}
            for action in chart.get("events", {}).get("splits", {}).values():
                effective = datetime.fromtimestamp(action["date"], zone).date().isoformat()
                if effective in splits:
                    raise ValueError("Duplicate captured split session")
                splits[effective] = number(action["numerator"]) / number(action["denominator"])
            yahoo = {}
            for index, timestamp in enumerate(chart["timestamp"]):
                day = datetime.fromtimestamp(timestamp, zone).date().isoformat()
                if not first <= day <= last:
                    continue
                if day in yahoo:
                    raise ValueError("Duplicate Yahoo session")
                factor = Decimal(1)
                for effective, ratio in splits.items():
                    if effective > day:
                        factor *= ratio
                yahoo[day] = ({field: number(quote[field.lower()][index]) for field in fields}, factor)
            if set(yahoo) != set(calendar):
                raise ValueError("Yahoo sessions differ from retained calendar")
            native = {}
            for row in corpus["MarketRows"]:
                item = row["Input"]
                if item["Symbol"] != symbol or item["Provider"] != "TwelveData":
                    continue
                day = item["TimestampUtc"][:10]
                if day not in calendar:
                    continue
                if day in native or item.get("SourceInstrumentId") != instrument_id or item.get("BarSize") != "1d" or not row.get("OriginalContentHash"):
                    raise ValueError("Ambiguous or unbound native daily OHLC observation")
                native[day] = {field: number(item[field]) for field in fields}
            if set(native) != set(calendar):
                raise ValueError("Native sessions differ from retained calendar")
            bars = []
            for day in sorted(calendar):
                original, (reference, factor) = native[day], yahoo[day]
                if original["Low"] > min(original["Open"], original["Close"]) or original["High"] < max(original["Open"], original["Close"]):
                    raise ValueError("Incoherent native OHLC")
                detail["ComparedSessions"] += 1
                for field in fields:
                    detail["ComparedPriceFields"] += 1
                    difference = abs(original[field] - reference[field] * factor)
                    allowance = tolerance_absolute + tolerance_relative * abs(original[field])
                    if difference > allowance:
                        if len(detail["MismatchExamples"]) < 10:
                            detail["MismatchExamples"].append({"Session": day, "Field": field, "Difference": str(difference), "Allowance": str(allowance)})
                        detail["MismatchedPriceFields"] = detail.get("MismatchedPriceFields", 0) + 1
                bars.append({"Session": day, "AvailableAt": calendar[day], **{field: float(original[field] / factor) for field in fields},
                             "Volume": None, "VolumeQualified": False})
            if detail.get("MismatchedPriceFields", 0):
                raise ValueError("Native OHLC fields disagree with captured split-normalized Yahoo reference")
            series.append({"Symbol": symbol, "Currency": "USD", "PriceConvention": report["PriceConvention"], "Bars": bars})
            report["QualifiedSymbols"].append(symbol)
            detail.update(FirstSession=bars[0]["Session"], LastSession=bars[-1]["Session"], CaptureSha256=captures[0]["Sha256"])
        except (KeyError, TypeError, ValueError, ArithmeticError) as error:
            detail["Blockers"].append(type(error).__name__ + ": " + str(error))
    return report, series


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--corpus", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--symbols", nargs="+", default=["SPY", "QQQ", "VGK", "EWJ", "EWH"])
    args = parser.parse_args()
    if args.corpus.stat().st_size > 20_000_000:
        raise ValueError("Oversized retained corpus")
    compressed = args.corpus.read_bytes()
    if hashlib.sha256(compressed).hexdigest() != COMPRESSED_SHA256:
        raise ValueError("Retained compressed trust anchor mismatch")
    with gzip.open(args.corpus, "rb") as stream:
        decoded = stream.read(100_000_001)
    if len(decoded) > 100_000_000 or hashlib.sha256(decoded).hexdigest() != DECODED_SHA256:
        raise ValueError("Retained decoded trust anchor mismatch")
    report, series = qualify_document(json.loads(decoded), args.symbols)
    report.update(CompressedSha256=COMPRESSED_SHA256, DecodedSha256=DECODED_SHA256,
                  ExecutedAtUtc=datetime.now(timezone.utc).isoformat())
    args.output.mkdir(parents=True, exist_ok=False)
    def save(name, value):
        with (args.output / name).open("x", encoding="utf-8") as stream:
            json.dump(value, stream, indent=2, allow_nan=False)
            stream.write("\n")
    save("audit.json", report)
    save("series.json", series)
    save("qualification.json", {"DataSha256": hashlib.sha256((args.output / "series.json").read_bytes()).hexdigest(),
         "CalendarVerified": True, "QualifiedSymbols": report["QualifiedSymbols"], "PriceConvention": report["PriceConvention"],
         "QualificationEvidence": {"AuditSha256": hashlib.sha256((args.output / "audit.json").read_bytes()).hexdigest(),
                                   "Rule": report["Rule"], "TemporalMode": report["TemporalMode"], "HistoricalAsKnownCertified": False}})
    print(json.dumps(report, allow_nan=False))
    # Financial blockers are retained in audit.json; a diagnostic run itself still completes.
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
