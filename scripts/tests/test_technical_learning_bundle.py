import copy
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("learning_bundle", ROOT / "scripts/technical-learning-bundle.py")
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


def manifest(name, sessions, classes):
    protocol = {"Name": name, "HorizonSessions": sessions, "Classes": classes,
                "Boundaries": list(range(len(classes) - 1)), "Currency": "USD"}
    return {"Horizons": [protocol], "Models": [{"Id": name + "-model", "Protocol": copy.deepcopy(protocol)}]}


class LearningBundleTests(unittest.TestCase):
    def test_compose_preserves_mixed_classes_and_refuses_duplicate_or_altered_contracts(self):
        sets = [manifest("Short", 5, ["StrongBearish", "Bearish", "Neutral", "Bullish", "StrongBullish"]),
                manifest("Medium", 63, ["Bearish", "Neutral", "Bullish"]), manifest("Long", 252, ["Bearish", "Neutral", "Bullish"])]
        original = copy.deepcopy(sets)
        result = MODULE.compose_modelsets(list(reversed(sets)))
        self.assertEqual([len(item["Classes"]) for item in result["Horizons"]], [5, 3, 3])
        self.assertEqual(sets, original)
        for bad in ([sets[0], sets[0]], [{**sets[0], "Models": []}],
                    [{**sets[0], "Horizons": [{**sets[0]["Horizons"][0], "Currency": "EUR"}]}]):
            with self.assertRaises(ValueError):
                MODULE.compose_modelsets(bad)

    def test_publication_requires_every_native_forecast_at_one_common_decision(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            sources = []
            for name, sessions in (("Short", 5), ("Medium", 63), ("Long", 252)):
                path = root / (name + ".json")
                path.write_text(json.dumps(manifest(name, sessions, ["Down", "Flat", "Up"])))
                sources.append(path)
            series = [{"Symbol": symbol, "Bars": [{"AvailableAt": "2026-01-02T21:00:00Z"}, {"AvailableAt": "2026-01-05T21:00:00Z"}]} for symbol in ("A", "B")]
            calls = []

            def executor(candidate, input_path, decision, output):
                calls.append(decision)
                bundle = json.loads(candidate.read_text())
                symbol = json.loads(input_path.read_text())["Symbol"]
                output.write_text(json.dumps({"Symbol": symbol, "AsOf": decision, "PredictiveValidation": "NotEstablished", "Horizons": [
                    {"Horizon": model["Protocol"]["Name"], "ModelId": model["Id"], "HorizonSessions": model["Protocol"]["HorizonSessions"],
                     "Probabilities": {name: 1 / 3 for name in model["Protocol"]["Classes"]}} for model in bundle["Models"]]}))

            result = MODULE.publish_bundle(sources, series, root / "issued", executor)
            self.assertEqual(result["Status"], "CompleteRetrospectiveBundle")
            self.assertEqual(len(calls), 2)
            self.assertEqual(len(set(calls)), 1)
            self.assertTrue((root / "issued/modelset.json").exists())
            self.assertFalse(result["ScientificGatePassed"])
            with self.assertRaises(FileExistsError):
                MODULE.publish_bundle(sources, series, root / "issued", executor)

            def invalid(candidate, input_path, decision, output):
                executor(candidate, input_path, decision, output)
                payload = json.loads(output.read_text())
                payload["Horizons"].pop()
                output.write_text(json.dumps(payload))

            with self.assertRaises(ValueError):
                MODULE.publish_bundle(sources, series, root / "failed", invalid)
            self.assertFalse((root / "failed/modelset.json").exists())

    def test_exploratory_profiles_are_explicit_and_do_not_replace_primary_definitions(self):
        policy = json.loads((ROOT / "research/technical-learning/execution-policy.json").read_text())
        recipes = {item["Name"]: item for item in policy["Recipes"]}
        for name, sessions in (("medium.three-class.exploratory", 63), ("long.three-class.exploratory", 252)):
            recipe = recipes[name]
            self.assertEqual(recipe["EvidenceScope"], "DataConstrainedExploratory")
            self.assertTrue(recipe["ProtocolDeviationReason"])
            request = json.loads((ROOT / "research/technical-learning" / recipe["Template"]).read_text())
            self.assertEqual(request["Horizons"][0]["HorizonSessions"], sessions)
            self.assertEqual(len(request["Horizons"][0]["Classes"]), 3)
            self.assertTrue(request["Folds"])
        self.assertEqual(recipes["medium.primary"]["MinimumPurgedTrainingYears"], 8)
        self.assertEqual(recipes["long.development"]["MinimumPurgedTrainingYears"], 10)
        for name in ("medium.primary", "long.development"):
            request = json.loads((ROOT / "research/technical-learning" / recipes[name]["Template"]).read_text())
            self.assertEqual(len(request["Horizons"][0]["Classes"]), 5)


if __name__ == "__main__":
    unittest.main()
