"""Exercise search isolation, paired uncertainty and immutable prospective evidence."""
import copy
import importlib.util
import json
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("learning_execution", ROOT / "scripts/technical-learning.py")
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


def observations(days=60, probability=.8):
    start = datetime(2020, 1, 1, 22, tzinfo=timezone.utc)
    result = []
    for day in range(days):
        for symbol in ("A", "B"):
            result.append({"Symbol": symbol, "AsOf": (start + timedelta(days=day)).isoformat(),
                           "LabelEndAt": (start + timedelta(days=day + 5)).isoformat(),
                           "Class": day % 2, "Probabilities": [probability, 1 - probability] if day % 2 == 0 else [1 - probability, probability],
                           "ReferenceProbabilities": [.5, .5], "Horizon": "Short", "HorizonSessions": 5,
                           "TargetId": "target", "ModelId": "model", "Fold": "f", "Algorithm": "LightGbm",
                           "Cohort": "Development", "ModelKnowledgeThrough": "2019-12-31T22:00:00Z"})
    return result


class LearningExecutionTests(unittest.TestCase):
    def test_execution_policy_controls_recipes_history_and_native_timeout(self):
        specification = importlib.util.spec_from_file_location("execution_runner", ROOT / "scripts/run-technical-learning.py")
        runner = importlib.util.module_from_spec(specification)
        specification.loader.exec_module(runner)
        policy = {"NativeTrialTimeoutSeconds": 120, "Recipes": [
            {"Name": "custom", "Template": "campaign.short.development.template.json", "MinimumPurgedTrainingYears": 7}]}
        self.assertEqual(runner.validate_execution_policy(policy)[0]["MinimumPurgedTrainingYears"], 7)
        for bad in ({**policy, "NativeTrialTimeoutSeconds": 0}, {**policy, "Recipes": policy["Recipes"] * 2},
                    {**policy, "Recipes": [{**policy["Recipes"][0], "Template": "../outside.json"}]}):
            with self.assertRaises(ValueError):
                runner.validate_execution_policy(bad)

    def test_grid_counts_unique_configs_and_preserves_target_and_holdout_isolation(self):
        request = json.loads((ROOT / "research/technical-learning/campaign.short.development.template.json").read_text())
        policy = json.loads((ROOT / "research/technical-learning/selection-policy.json").read_text())
        original = copy.deepcopy(request)

        trials = MODULE.enumerate_trials(request, policy)

        self.assertEqual(len(trials), 18)
        self.assertEqual(len({trial["Id"] for trial in trials}), 18)
        self.assertEqual(request, original)
        for trial in trials:
            self.assertEqual(trial["Request"]["Horizons"][0]["Boundaries"], request["Horizons"][0]["Boundaries"])
            self.assertEqual(len(trial["Request"]["Algorithms"]), 1)
            self.assertEqual(trial["Request"].get("EvaluationSeries", []), [])
        policy["MaximumUniqueConfigurationsPerHorizon"] = 17
        with self.assertRaises(ValueError):
            MODULE.enumerate_trials(request, policy)

    def test_paired_blocks_preserve_dates_and_produce_reproducible_skill_and_diagnostics(self):
        rows = observations()

        first = MODULE.evaluate_observations(rows, block_sessions=10, replicates=200, seed=1919, minimum_blocks=4)
        replay = MODULE.evaluate_observations(list(reversed(rows)), block_sessions=10, replicates=200, seed=1919, minimum_blocks=4)

        self.assertEqual(first, replay)
        self.assertAlmostEqual(first["BrierSkill"], .84)
        self.assertAlmostEqual(first["SkillInterval"]["Lower"], .84)
        self.assertEqual(first["DateGroups"], 60)
        self.assertEqual(first["Rows"], 120)
        self.assertEqual(first["EffectiveNonoverlappingBlocks"], 6)
        self.assertEqual(first["ScientificGatePassed"], False)
        self.assertEqual(first["PredictiveValidation"], "NotEstablished")
        self.assertEqual(sum(sum(row) for row in first["ConfusionMatrix"]), 120)
        self.assertEqual(set(first["ByAsset"]), {"A", "B"})

    def test_uncertainty_rejects_duplicates_mixed_targets_leakage_and_invalid_probabilities(self):
        for mutate in (
                lambda rows: rows.append(copy.deepcopy(rows[0])),
                lambda rows: rows[0].update(TargetId="other"),
                lambda rows: rows[0].update(Probabilities=[.8, .8]),
                lambda rows: rows[0].update(ModelKnowledgeThrough=rows[0]["AsOf"]),
                lambda rows: rows[0].update(LabelEndAt=rows[0]["AsOf"]),
                lambda rows: rows[0].update(Class=True)):
            rows = observations()
            mutate(rows)
            with self.assertRaises(ValueError):
                MODULE.evaluate_observations(rows, block_sessions=10, replicates=100)
        with self.assertRaises(ValueError):
            MODULE.evaluate_observations(observations(), block_sessions=0, replicates=100)

    def test_short_history_and_zero_reference_block_scientific_claims(self):
        result = MODULE.evaluate_observations(observations(10), block_sessions=10, replicates=100, minimum_blocks=4)
        self.assertEqual(result["EvidenceState"], "InsufficientEvidence")
        self.assertIsNone(result["SkillInterval"])
        rows = observations()
        for row in rows:
            row["ReferenceProbabilities"] = [1, 0] if row["Class"] == 0 else [0, 1]
        result = MODULE.evaluate_observations(rows, block_sessions=10, replicates=100)
        self.assertIsNone(result["BrierSkill"])
        self.assertIsNone(result["SkillInterval"])

    def test_long_diagnostic_keeps_all_assets_at_nonoverlapping_decisions_and_flags_missing_classes(self):
        rows = observations(510)
        thinned = MODULE.nonoverlapping_decisions(rows, 252)
        self.assertEqual(len(thinned), 6)
        self.assertEqual(len({row["AsOf"] for row in thinned}), 3)
        for row in rows:
            row["Class"] = 0
        result = MODULE.evaluate_observations(rows, block_sessions=252, replicates=100)
        self.assertEqual(result["UnsupportedObservedClasses"], [1])
        self.assertIsNone(result["SkillInterval"])

    def test_ranking_requires_complete_folds_and_uses_logloss_then_simple_model(self):
        records = [dict(Id="tree", Algorithm="LightGbm", FeatureSet="All50", Settings={"NumberOfLeaves": 7},
                        Status="Succeeded", Rows=100, RelativeLogLoss=-.1, CompletedFolds=["a", "b"]),
                   dict(Id="linear", Algorithm="LogisticRegression", FeatureSet="Core14", Settings={},
                        Status="Succeeded", Rows=100, RelativeLogLoss=-.1, CompletedFolds=["a", "b"]),
                   dict(Id="incomplete", Algorithm="LightGbm", FeatureSet="Core14", Settings={},
                        Status="Succeeded", Rows=100, RelativeLogLoss=-1, CompletedFolds=["a"])]
        self.assertEqual(MODULE.select_candidate(records, ["a", "b"])["Id"], "linear")
        with self.assertRaises(ValueError):
            MODULE.select_candidate(records[2:], ["a", "b"])

    def test_search_archives_plan_failures_and_selects_before_external_evaluation(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            request = json.loads((ROOT / "research/technical-learning/campaign.short.development.template.json").read_text())
            request["Series"] = [{"Symbol": "SPY", "Bars": []}]
            request["Folds"] = [request["Folds"][0]]
            policy = json.loads((ROOT / "research/technical-learning/selection-policy.json").read_text())
            policy["FeatureSets"] = {"Core14": policy["FeatureSets"]["Core14"]}
            policy["Algorithms"] = {"LogisticRegression": policy["Algorithms"]["LogisticRegression"]}
            policy["DeclaredGridConfigurationsPerHorizon"] = 1
            for name, value in (("request.json", request), ("policy.json", policy)):
                (root / name).write_text(json.dumps(value))
            calls = []

            def executor(trial_request, output):
                calls.append(trial_request)
                self.assertTrue((root / "run/plan.json").exists())
                output.mkdir()
                report = {"Results": [{"Fold": request["Folds"][0]["Id"], "Rows": 10, "LogLoss": .4, "BaselineLogLoss": .6}]}
                (output / "report.json").write_text(json.dumps(report))

            result = MODULE.run_search(root / "request.json", root / "policy.json", root / "run", executor)

            self.assertEqual(result["Status"], "DevelopmentCandidateSelected")
            self.assertEqual(len(calls), 1)
            self.assertTrue((root / "run/selection.json").exists())
            self.assertEqual(result["PredictiveValidation"], "NotEstablished")
            with self.assertRaises(FileExistsError):
                MODULE.run_search(root / "request.json", root / "policy.json", root / "run", executor)

            def failure(trial_request, output):
                raise RuntimeError("native failure")

            failed = MODULE.run_search(root / "request.json", root / "policy.json", root / "failed", failure)
            self.assertEqual(failed["Status"], "NoEligibleCandidate")
            self.assertIn("native failure", (root / "failed/trials.jsonl").read_text())


if __name__ == "__main__":
    unittest.main()
