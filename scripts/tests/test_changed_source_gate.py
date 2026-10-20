import os
from pathlib import Path
import subprocess
import tempfile
import unittest


class ChangedSourceGateTests(unittest.TestCase):
    def verify(self, production_change=False, changed_hits=1, instrument_changed=True, unchanged_hits=1,
               event_environment=None):
        with tempfile.TemporaryDirectory() as directory:
            repository = Path(directory)

            def git(*args):
                return subprocess.run(["git", *args], cwd=repository, check=True,
                                      capture_output=True, text=True)

            source = repository / "src/Example/Store.cs"
            source.parent.mkdir(parents=True)
            source.with_suffix(".csproj").write_text("<Project />")
            source.write_text("class Store {\npublic int Read() => 1;\n}\n")
            git("init")
            git("config", "user.name", "Test")
            git("config", "user.email", "test@example.com")
            git("add", ".")
            git("commit", "-m", "Baseline")
            git("branch", "baseline")
            git("remote", "add", "origin", str(repository))
            if production_change:
                source.write_text("class Store {\npublic int Read() => 2;\n}\n")
            else:
                (repository / "test-only.txt").write_text("Test-only increment")
            git("add", ".")
            git("commit", "-m", "Candidate")

            projects = ["Industrial.SmokeTests", "Discovery.SmokeTests", "DiscoveryLearning.SmokeTests",
                        "HistoricalValidation.Tests", "DocumentProcessing.Tests", "Ingestion.Tests",
                        "UnitTests", "IntegrationTests", "DataCertification", "Technical.ML.Tests"]
            for project in projects:
                folder = repository / "TestResults" / project
                folder.mkdir(parents=True)
                (folder / (project + ".trx")).write_text(
                    '<TestRun><Counters total="1" executed="1" /></TestRun>')
            lines = ''.join(f'<line number="{number}" hits="{changed_hits if number == 2 else unchanged_hits}" />'
                            for number in range(1, 11) if number != 2 or instrument_changed)
            (repository / "TestResults/coverage.cobertura.xml").write_text(
                '<coverage><packages><package><classes><class filename="src/Example/Store.cs">'
                '<lines>' + lines + '</lines></class></classes></package></packages></coverage>')
            script = Path(__file__).resolve().parents[1] / "verify-test-results.py"
            return subprocess.run(["python3", str(script)], cwd=repository, capture_output=True,
                                  text=True, env={**os.environ, "ALGOTRADER_COVERAGE_BASE_REF": "",
                                                  "GITHUB_BASE_REF": "baseline",
                                                  **(event_environment or {})})

    def test_test_only_change_keeps_global_gate_and_skips_empty_changed_source_metric(self):
        result = self.verify()

        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Changed C# line coverage: not applicable", result.stdout)

    def test_uncovered_changed_production_line_still_fails(self):
        result = self.verify(production_change=True, changed_hits=0)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("changed C# source line coverage is below 80.0%", result.stderr)

    def test_test_only_change_below_global_threshold_still_fails(self):
        result = self.verify(unchanged_hits=0)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("production C# line coverage is below 80.0%", result.stderr)

    def test_uninstrumented_changed_production_source_still_fails(self):
        result = self.verify(production_change=True, instrument_changed=False)

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("no changed C# source lines were instrumented", result.stderr)

    def test_covered_changed_production_source_passes(self):
        result = self.verify(production_change=True)

        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Changed C# line coverage: 1/1 (100.0%)", result.stdout)

    def test_push_with_empty_github_base_still_measures_changed_source(self):
        result = self.verify(production_change=True, event_environment={
            "GITHUB_BASE_REF": "", "ALGOTRADER_COVERAGE_BASE_REF": "baseline"})

        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Changed C# line coverage: 1/1 (100.0%)", result.stdout)

    def test_push_with_uncovered_changed_source_still_fails(self):
        result = self.verify(production_change=True, changed_hits=0, event_environment={
            "GITHUB_BASE_REF": "", "ALGOTRADER_COVERAGE_BASE_REF": "baseline"})

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("changed C# source line coverage is below 80.0%", result.stderr)

    def test_explicit_coverage_base_overrides_event_specific_base(self):
        result = self.verify(production_change=True, event_environment={
            "GITHUB_BASE_REF": "missing-event-ref", "ALGOTRADER_COVERAGE_BASE_REF": "baseline"})

        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Changed C# line coverage: 1/1 (100.0%)", result.stdout)

    def test_github_actions_without_any_coverage_base_fails_closed(self):
        result = self.verify(production_change=True, event_environment={
            "GITHUB_ACTIONS": "true", "GITHUB_BASE_REF": "",
            "ALGOTRADER_COVERAGE_BASE_REF": ""})

        self.assertNotEqual(result.returncode, 0)
        self.assertIn("coverage base reference is required", result.stderr)


if __name__ == "__main__":
    unittest.main()
