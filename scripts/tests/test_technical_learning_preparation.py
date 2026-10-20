"""Financial boundary tests for the offline learning preparation kit."""
import importlib.util
import json
import math
import tempfile
import unittest
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("prepare_technical_learning", ROOT / "scripts/prepare-technical-learning.py")
PREP = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PREP)


class TechnicalLearningPreparationTests(unittest.TestCase):
    def series(self, symbol="A", count=1200):
        start = date(2000, 1, 1)
        bars = []
        for i in range(count):
            price = 100 * math.exp(.3 * math.sin(i * .04))
            session = start + timedelta(days=i)
            bars.append(dict(Session=session.isoformat(), AvailableAt=session.isoformat() + "T22:00:00+00:00",
                             Open=price, High=price * 1.01, Low=price * .99, Close=price))
        return dict(Symbol=symbol, Currency="USD", PriceConvention="SplitAdjustedOHLCNoDividends", Bars=bars)

    def request(self):
        return dict(DatasetVersion="test", Series=[], Horizons=[dict(Name="Short", HorizonSessions=5,
                    Boundaries=[-.03, -.01, .01, .03], Classes=["SB", "B", "N", "U", "SU"],
                    RoundTripCostBps=20, TargetKind="AbsoluteNetReturn", Currency="USD", MinimumClassSupport=1)],
                    Folds=[dict(Id="fold", CalibrationStart="2001-06-01T00:00:00+00:00",
                                TestStart="2002-06-01T00:00:00+00:00", TestEnd="2003-01-01T00:00:00+00:00")],
                    EvaluationCutoff="2003-04-01T00:00:00+00:00")

    def test_audit_real_rows_uses_purged_mature_labels_and_known_feature_warmup(self):
        series = self.series()
        result = PREP.audit_campaign(self.request(), [series], ["A"], minimum_training_years=0)
        self.assertTrue(result["Ready"], result["Blockers"])
        fold = result["Folds"][0]
        self.assertEqual(sum(fold["TrainClasses"]), fold["TrainRows"])
        self.assertEqual(sum(fold["CalibrationClasses"]), fold["CalibrationRows"])
        self.assertLess(fold["TrainingKnowledgeThrough"], "2001-06-01T00:00:00+00:00")
        self.assertLess(fold["CalibrationKnowledgeThrough"], "2002-06-01T00:00:00+00:00")
        self.assertLessEqual(fold["TestKnowledgeThrough"], self.request()["EvaluationCutoff"])

    def test_audit_close_only_and_reinvestment_series_are_rejected(self):
        series = self.series()
        series["PriceConvention"] = "ReinvestGrossAtEventClose-v1"
        series["Bars"][300].pop("Open")
        result = PREP.audit_campaign(self.request(), [series], ["A"], 0)
        self.assertFalse(result["Ready"])
        self.assertTrue(any("PriceConvention" in reason for reason in result["Blockers"]))
        self.assertTrue(any("OHLC" in reason for reason in result["Blockers"]))

    def test_audit_duplicates_future_availability_and_bad_candle_fail_closed(self):
        series = self.series()
        series["Bars"][300]["Session"] = series["Bars"][299]["Session"]
        series["Bars"][301]["High"] = 1
        series["Bars"][302]["AvailableAt"] = "2000-01-01T22:00:00+00:00"
        result = PREP.audit_campaign(self.request(), [series], ["A"], 0)
        self.assertFalse(result["Ready"])

    def test_audit_no_future_labels_or_insufficient_history_are_not_qualified(self):
        request = self.request()
        request["EvaluationCutoff"] = "2002-06-04T00:00:00+00:00"
        result = PREP.audit_campaign(request, [self.series()], ["A"], 8)
        self.assertFalse(result["Ready"])
        self.assertTrue(any("history" in reason.lower() for reason in result["Blockers"]))
        self.assertTrue(any("cutoff" in reason.lower() for reason in result["Blockers"]))

    def test_audit_missing_assets_empty_folds_and_class_starvation_block(self):
        request = self.request()
        series = self.series()
        for bar in series["Bars"]:
            bar.update(Open=100, High=101, Low=99, Close=100)
        result = PREP.audit_campaign(request, [series], ["A", "MISSING"], 0)
        self.assertFalse(result["Ready"])
        self.assertTrue(any("MISSING" in reason for reason in result["Blockers"]))
        self.assertTrue(any("class" in reason.lower() for reason in result["Blockers"]))
        request["Folds"] = []
        self.assertFalse(PREP.audit_campaign(request, [series], ["A"], 0)["Ready"])

    def test_audit_future_mutation_does_not_change_earlier_feature_label_inventory(self):
        request = self.request()
        series = self.series(count=1500)
        before = PREP.audit_campaign(request, [series], ["A"], 0)
        for bar in series["Bars"]:
            if bar["AvailableAt"] > request["EvaluationCutoff"]:
                for field in ["Open", "High", "Low", "Close"]:
                    bar[field] *= 5
        self.assertEqual(PREP.audit_campaign(request, [series], ["A"], 0), before)

    def test_prepare_requires_bound_qualification_and_preserves_original_inputs(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            data = root / "data.json"
            template = root / "template.json"
            evidence = root / "qualification.json"
            output = root / "new-output"
            data.write_text(json.dumps([self.series("A"), self.series("HELDOUT")]))
            template.write_text(json.dumps(self.request()))
            receipt = dict(DataSha256="WRONG", QualifiedSymbols=["A"], PriceConvention="SplitAdjustedOHLCNoDividends",
                           CalendarVerified=True, QualificationEvidence="operator-reviewed-test-fixture")
            evidence.write_text(json.dumps(receipt))
            with self.assertRaises(ValueError):
                PREP.prepare(data, template, evidence, output, ["A"], 0)
            self.assertFalse((output / "request.json").exists())
            receipt["DataSha256"] = PREP.file_hash(data)
            evidence.write_text(json.dumps(receipt))
            PREP.prepare(data, template, evidence, output, ["A"], 0)
            prepared = json.loads((output / "request.json").read_text())
            self.assertEqual([row["Symbol"] for row in prepared["Series"]], ["A"])
            self.assertEqual(json.loads((output / "input-receipt.json").read_text())["DataSha256"], receipt["DataSha256"])
            self.assertEqual(len(json.loads(data.read_text())), 2)
            with self.assertRaises(FileExistsError):
                PREP.prepare(data, template, evidence, output, ["A"], 0)


if __name__ == "__main__":
    unittest.main()
