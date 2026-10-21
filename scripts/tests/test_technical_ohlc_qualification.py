import copy
import hashlib
import importlib.util
import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("technical_ohlc", ROOT / "scripts/qualify-technical-ohlc.py")
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class OhlcQualificationTests(unittest.TestCase):
    def corpus(self):
        chart = {"chart": {"error": None, "result": [{"meta": {"symbol": "SPY", "currency": "USD", "exchangeTimezoneName": "America/New_York", "dataGranularity": "1d"},
            "timestamp": [1577975400, 1578061800], "indicators": {"quote": [{"open": [50, 51], "high": [52, 53], "low": [49, 50], "close": [51, 52]}]},
            "events": {"splits": {"later": {"date": 1578321000, "numerator": 2, "denominator": 1}}}}]}}
        raw = json.dumps(chart)
        digest = hashlib.sha256(raw.encode()).hexdigest()
        days = ["2020-01-02", "2020-01-03"]
        package = {"From": days[0], "To": days[-1], "CapturedAtUtc": "2020-02-01T00:00:00Z",
                   "Sources": [{"Symbol": "SPY", "InstrumentId": "spy", "Currency": "USD", "CaptureSha256": digest}]}
        rows = [{"OriginalContentHash": "original", "Input": {"Symbol": "SPY", "Provider": "TwelveData", "TimestampUtc": day + "T21:00:00Z",
                    "Open": 100 + 2 * index, "High": 104 + 2 * index, "Low": 98 + 2 * index, "Close": 102 + 2 * index,
                    "SourceInstrumentId": "spy", "BarSize": "1d"}} for index, day in enumerate(days)]
        return {"Configuration": {"Instruments": [{"Symbol": "SPY", "InstrumentId": "spy"}]}, "PriceReferencePackageText": json.dumps(package),
                "Calendar": {"CalendarId": "US_EQUITY", "Days": [{"Date": day, "OpenUtc": day + "T14:30:00Z", "CloseUtc": day + "T21:00:00Z"} for day in days]},
                "YahooCaptures": [{"Sha256": digest, "RawText": raw}], "MarketRows": rows}

    def test_full_ohlc_crosscheck_reverses_later_splits_and_masks_volume(self):
        report, series = MODULE.qualify_document(self.corpus(), ["SPY"])
        self.assertEqual(report["QualifiedSymbols"], ["SPY"])
        self.assertEqual(series[0]["Bars"][0]["Open"], 50)
        self.assertEqual(series[0]["Bars"][0]["Close"], 51)
        self.assertIsNone(series[0]["Bars"][0]["Volume"])
        self.assertFalse(series[0]["Bars"][0]["VolumeQualified"])
        self.assertEqual(series[0]["Bars"][0]["AvailableAt"], "2020-01-02T21:00:00Z")
        self.assertFalse(report["HistoricalAsKnownCertified"])

    def test_close_agreement_does_not_hide_high_low_disagreement_or_missing_sessions(self):
        for mutate in (lambda corpus: corpus["MarketRows"][0]["Input"].update(High=110),
                       lambda corpus: corpus["MarketRows"].pop(),
                       lambda corpus: corpus["MarketRows"].append(copy.deepcopy(corpus["MarketRows"][0])),
                       lambda corpus: corpus["YahooCaptures"][0].update(RawText="{}")):
            corpus = self.corpus()
            mutate(corpus)
            report, series = MODULE.qualify_document(corpus, ["SPY"])
            self.assertEqual(series, [])
            self.assertEqual(report["QualifiedSymbols"], [])
            self.assertTrue(report["Assets"][0]["Blockers"])


if __name__ == "__main__":
    unittest.main()
