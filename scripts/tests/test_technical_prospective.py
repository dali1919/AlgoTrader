import importlib.util
import json
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("prospective", ROOT / "scripts/technical-prospective.py")
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class ProspectiveTests(unittest.TestCase):
    def setup_run(self, root):
        modelset = {"Horizons": [{"Name": "Short", "HorizonSessions": 2, "Classes": ["Down", "Up"], "Boundaries": [0],
                    "RoundTripCostBps": 20, "TargetKind": "AbsoluteNetReturn"}],
                    "Models": [{"Id": "native-model", "Protocol": {"Name": "Short", "TargetId": "target"},
                                "CalibrationKnowledgeThrough": "2019-01-01T22:00:00Z"}]}
        (root / "search/trial").mkdir(parents=True)
        (root / "preparation").mkdir()
        for path, value in (("search/trial/modelset.json", modelset), ("search/selected.request.json", {"DatasetVersion": "bound"}),
                            ("search/trial/report.json", {"Results": []}), ("preparation/request.json", {"DatasetVersion": "bound"}),
                            ("policy.json", {"AutomaticTrading": False, "Uncertainty": {"BlockSessions": 20}})):
            (root / path).write_text(json.dumps(value))
        selected = {"Id": "trial", "Status": "Succeeded", "ReportSha256": MODULE.file_hash(root / "search/trial/report.json")}
        (root / "search/selection.json").write_text(json.dumps({"Status": "DevelopmentCandidateSelected", "Selected": selected,
            "SelectedRequestSha256": MODULE.file_hash(root / "search/selected.request.json")}))
        (root / "preparation/input-receipt.json").write_text(json.dumps({"Status": "ReadyForDeclaredRetrospectiveResearch",
            "RequestSha256": MODULE.file_hash(root / "preparation/request.json"), "DataSha256": "data"}))
        (root / "search/plan.json").write_text(json.dumps({"RequestSha256": MODULE.file_hash(root / "preparation/request.json")}))
        (root / "search/trial/observations.jsonl").write_text(json.dumps({"ModelId": "native-model", "TargetId": "target"}) + "\n")
        return modelset

    def test_registration_uses_actual_time_binds_artifacts_and_refuses_reuse(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            self.setup_run(root)
            registration = MODULE.register(root / "search", root / "preparation", root / "policy.json", root / "registered", "a" * 40)
            self.assertLessEqual(MODULE.utc(registration["RecordedAtUtc"]), datetime.now(timezone.utc))
            self.assertEqual(registration["PredictiveValidation"], "NotEstablished")
            self.assertEqual(registration["ModelIds"], ["native-model"])
            with self.assertRaises(FileExistsError):
                MODULE.register(root / "search", root / "preparation", root / "policy.json", root / "registered", "a" * 40)

    def test_forecast_and_mature_outcome_are_hash_chained_and_backdating_is_rejected(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            self.setup_run(root)
            MODULE.register(root / "search", root / "preparation", root / "policy.json", root / "registered", "a" * 40)
            registration = json.loads((root / "registered/registration.json").read_text())
            # Use a deterministic clock in the library API; the CLI never exposes clock overrides.
            decision = MODULE.utc(registration["RecordedAtUtc"]) + timedelta(days=1)
            bars = [{"Session": (decision + timedelta(days=i)).date().isoformat(), "AvailableAt": (decision + timedelta(days=i)).isoformat(),
                     "Open": 100, "High": 112, "Low": 99, "Close": 110} for i in range(3)]
            series = {"Symbol": "SPY", "Currency": "USD", "PriceConvention": "SplitAdjustedOHLCNoDividends", "Bars": bars}
            (root / "series.json").write_text(json.dumps(series))
            receipt = {"DataSha256": MODULE.file_hash(root / "series.json"), "CalendarVerified": True,
                       "PriceConvention": series["PriceConvention"], "QualifiedSymbols": ["SPY"], "QualificationEvidence": "test fixture"}
            (root / "qualification.json").write_text(json.dumps(receipt))
            forecast = {"Symbol": "SPY", "AsOf": decision.isoformat(), "Currency": "USD", "PriceConvention": series["PriceConvention"],
                        "Horizons": [{"Horizon": "Short", "HorizonSessions": 2, "TargetId": "target", "ModelId": "native-model",
                                      "Probabilities": {"Down": .2, "Up": .8}}]}
            (root / "forecast.json").write_text(json.dumps(forecast))
            with self.assertRaises(ValueError):
                MODULE.record_forecast(root / "registered", root / "forecast.json", root / "series.json", root / "qualification.json")
            MODULE.record_forecast(root / "registered", root / "forecast.json", root / "series.json", root / "qualification.json", now=decision + timedelta(seconds=1))
            with self.assertRaises(ValueError):
                MODULE.record_forecast(root / "registered", root / "forecast.json", root / "series.json", root / "qualification.json", now=decision + timedelta(seconds=2))
            self.assertEqual(MODULE.record_outcomes(root / "registered", root / "series.json", root / "qualification.json", now=decision + timedelta(days=1)), 0)
            self.assertEqual(MODULE.record_outcomes(root / "registered", root / "series.json", root / "qualification.json", now=decision + timedelta(days=3)), 1)
            self.assertEqual(MODULE.record_outcomes(root / "registered", root / "series.json", root / "qualification.json", now=decision + timedelta(days=4)), 0)
            events = MODULE.read_journal(root / "registered")
            self.assertEqual(len(events), 2)
            self.assertAlmostEqual(events[1]["Payload"]["ActualReturn"], .0978)
            self.assertEqual(events[1]["Payload"]["ActualClass"], "Up")
            journal = root / "registered/events.jsonl"
            journal.write_text(journal.read_text().replace('"ActualReturn": 0.0978', '"ActualReturn": 0.9'))
            # Modify a field independent of floating point JSON rendering.
            journal.write_text(journal.read_text().replace('"ActualClass": "Up"', '"ActualClass": "Down"'))
            with self.assertRaises(ValueError):
                MODULE.read_journal(root / "registered")

    def test_registration_rejects_modified_selection_or_unready_inputs(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            self.setup_run(root)
            (root / "search/selected.request.json").write_text("{}")
            with self.assertRaises(ValueError):
                MODULE.register(root / "search", root / "preparation", root / "policy.json", root / "registered", "a" * 40)
            self.assertFalse((root / "registered").exists())

    def test_registration_rejects_a_different_ready_preparation(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            self.setup_run(root)
            (root / "preparation/request.json").write_text('{"DatasetVersion":"other"}')
            receipt = json.loads((root / "preparation/input-receipt.json").read_text())
            receipt["RequestSha256"] = MODULE.file_hash(root / "preparation/request.json")
            (root / "preparation/input-receipt.json").write_text(json.dumps(receipt))
            with self.assertRaises(ValueError):
                MODULE.register(root / "search", root / "preparation", root / "policy.json", root / "registered", "a" * 40)


if __name__ == "__main__":
    unittest.main()
