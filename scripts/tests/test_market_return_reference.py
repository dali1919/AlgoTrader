import copy
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import unittest
from market_return_reference import verify_return_reference


def fixture():
    source = {"VersionId": "reference-v1", "PublishedAtUtc": "2020-01-01T00:00:00Z",
              "CapturedAtUtc": "2020-01-02T00:00:00Z", "ContentSha256": "a" * 64}
    return {"Convention": "ReinvestGrossAtEventClose-v1", "InstrumentId": "issuer", "Currency": "USD",
            "CutoffUtc": "2020-02-01T00:00:00Z", "KnownByUtc": "2020-02-02T00:00:00Z",
            "AbsoluteTolerance": "0.00000001", "RelativeTolerance": "0",
            "Prices": [{"Session": "2020-01-03", "Close": "100", "AdjustedClose": "25", "Source": source, "AdjustedSource": source},
                       {"Session": "2020-01-06", "Close": "25", "AdjustedClose": "25", "Source": source, "AdjustedSource": source}],
            "Actions": [{"ExSession": "2020-01-06", "SplitRatio": "4", "CashPerOldShare": "0",
                         "CashCurrency": "USD", "CashFxToPriceCurrency": "1", "Source": source, "AdjustedSource": source}]}


class MarketReturnReferenceTests(unittest.TestCase):
    def test_split_preserves_wealth_and_detects_unadjusted_series(self):
        doc = fixture()
        self.assertTrue(verify_return_reference(doc)["Accepted"])
        doc["Prices"][0]["AdjustedClose"] = "100"
        self.assertFalse(verify_return_reference(doc)["Accepted"])

    def test_reverse_split_preserves_wealth(self):
        doc = fixture()
        doc["Actions"][0]["SplitRatio"] = "0.25"
        doc["Prices"][1]["Close"] = "400"
        self.assertTrue(verify_return_reference(doc)["Accepted"])

    def test_gross_cash_reinvested_at_event_close_in_declared_fx(self):
        doc = fixture()
        doc["Actions"][0].update(SplitRatio="1", CashPerOldShare="2", CashCurrency="EUR", CashFxToPriceCurrency="1.5",
                                  FxSource=copy.deepcopy(doc["Actions"][0]["Source"]))
        doc["Prices"][1].update(Close="97", AdjustedClose="25")
        self.assertTrue(verify_return_reference(doc)["Accepted"])
        doc["Actions"][0]["CashFxToPriceCurrency"] = "1"
        self.assertFalse(verify_return_reference(doc)["Accepted"])

    def test_reinvestment_compounds_and_does_not_hide_offsetting_errors(self):
        doc = fixture()
        doc["Actions"] = []
        doc["Prices"][1].update(Close="110", AdjustedClose="27.5")
        third = copy.deepcopy(doc["Prices"][1]); third.update(Session="2020-01-07", Close="121", AdjustedClose="30.25")
        doc["Prices"].append(third)
        self.assertTrue(verify_return_reference(doc)["Accepted"])
        doc["Prices"][1]["AdjustedClose"] = "30"
        self.assertFalse(verify_return_reference(doc)["Accepted"])

    def test_cutoff_with_nonzero_offset_is_compared_as_utc(self):
        doc = fixture()
        doc["CutoffUtc"] = "2020-01-06T00:30:00+14:00"

        with self.assertRaises(ValueError):
            verify_return_reference(doc)

    def test_invalid_or_ambiguous_evidence_rejected(self):
        changes = [
            lambda d: d.update(Convention="Unspecified"),
            lambda d: d.update(AbsoluteTolerance="NaN"),
            lambda d: d.update(RelativeTolerance="-1"),
            lambda d: d["Prices"][0].update(Close="0"),
            lambda d: d["Prices"][0].update(AdjustedClose="Infinity"),
            lambda d: d["Prices"].reverse(),
            lambda d: d["Actions"].append(copy.deepcopy(d["Actions"][0])),
            lambda d: d["Actions"][0].update(ExSession="2020-01-07"),
            lambda d: d["Actions"][0].update(SplitRatio="0"),
            lambda d: d["Actions"][0].update(CashPerOldShare="-1"),
            lambda d: d["Actions"][0].update(CashFxToPriceCurrency="0"),
            lambda d: d["Actions"][0].update(CashCurrency="EUR"),
            lambda d: d["Actions"][0]["Source"].update(PublishedAtUtc="2021-01-01T00:00:00Z"),
            lambda d: d["Actions"][0]["Source"].update(CapturedAtUtc="2021-01-01T00:00:00Z"),
            lambda d: d["Actions"][0]["Source"].update(ContentSha256="bad"),
            lambda d: d["Prices"][0]["Source"].update(PublishedAtUtc="2020-01-01T00:00:00"),
        ]
        for change in changes:
            with self.subTest(change=change):
                doc = copy.deepcopy(fixture()); change(doc)
                with self.assertRaises(ValueError):
                    verify_return_reference(doc)
