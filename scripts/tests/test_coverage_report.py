import sys
import ast
import subprocess
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from coverage_report import merge_production_coverage


class CoverageReportTests(unittest.TestCase):
    def test_changed_coverage_includes_identically_moved_production_source(self):
        with tempfile.TemporaryDirectory() as directory:
            repository = Path(directory)
            source = repository / "src" / "Old" / "Store.cs"
            source.parent.mkdir(parents=True)
            source.write_text("class Store { public int Read() => 42; }\n")
            def git(*args):
                return subprocess.run(["git", *args], cwd=repository, check=True,
                                      capture_output=True, text=True).stdout
            git("init")
            git("add", ".")
            git("-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "-m", "Baseline")
            baseline = git("rev-parse", "HEAD").strip()
            target = repository / "src" / "New" / "Store.cs"
            target.parent.mkdir(parents=True)
            source.rename(target)
            git("add", ".")
            git("-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "-m", "Move")
            script = Path(__file__).resolve().parents[1] / "verify-test-results.py"
            tree = ast.parse(script.read_text())
            command = next(node for node in ast.walk(tree) if isinstance(node, ast.List)
                           and any(isinstance(item, ast.Constant) and item.value == "--diff-filter=AM"
                                   for item in node.elts))
            options = [item.value for item in command.elts if isinstance(item, ast.Constant)]

            diff = git(*options[1:-2], baseline + "...HEAD", "--", "src")

            self.assertIn("+++ b/src/New/Store.cs", diff)
            self.assertIn("+class Store { public int Read() => 42; }", diff)

    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.repository = Path(self.directory.name)
        for project in ("AlgoTrader.Application", "AlgoTrader.Quant"):
            directory = self.repository / "src" / project
            directory.mkdir(parents=True)
            (directory / (project + ".csproj")).write_text("<Project />")
            (directory / "Shared.cs").write_text("// source")
        tests = self.repository / "tests" / "Shared"
        tests.mkdir(parents=True)
        (tests / "Helper.cs").write_text("// helper")

    def report(self, name, root, entries):
        classes = "".join(f'<class filename="{filename}"><lines><line number="10" hits="{hits}" />'
                          '</lines></class>' for filename, hits in entries)
        path = self.repository / name
        path.write_text(f'<coverage><sources><source>{root}</source></sources>'
                        f'<packages><package><classes>{classes}</classes></package></packages></coverage>')
        return path

    def test_merge_resolves_source_roots_and_unions_hits_without_double_counting(self):
        reports = [self.report("one.xml", "/runner/repo/src/AlgoTrader.Application/", [("Shared.cs", 1)]),
                   self.report("two.xml", "/runner/repo/src", [("AlgoTrader.Application/Shared.cs", 0),
                                                              ("AlgoTrader.Quant/Shared.cs", 0)]),
                   self.report("three.xml", "/runner/repo", [("src/AlgoTrader.Quant/Shared.cs", 2),
                                                               ("tests/Shared/Helper.cs", 200)])]

        hits = merge_production_coverage(reports, self.repository)

        self.assertEqual(hits, {("src/AlgoTrader.Application/Shared.cs", "10"): 1,
                                ("src/AlgoTrader.Quant/Shared.cs", "10"): 2})

    def test_merge_rejects_ambiguous_filename_instead_of_choosing_wrong_project(self):
        report = self.report("ambiguous.xml", "/runner/repo", [("Shared.cs", 1)])

        with self.assertRaisesRegex(ValueError, "Cannot resolve"):
            merge_production_coverage([report], self.repository)

    def test_merge_rejects_missing_production_assembly(self):
        report = self.report("missing.xml", "/runner/repo", [("src/AlgoTrader.Quant/Shared.cs", 1)])

        with self.assertRaisesRegex(ValueError, "AlgoTrader.Application"):
            merge_production_coverage([report], self.repository)

    def test_merge_normalizes_windows_paths(self):
        report = self.report("windows.xml", "C:\\repo\\src", [("AlgoTrader.Application\\Shared.cs", 1),
                                                                 ("AlgoTrader.Quant\\Shared.cs", 0)])

        hits = merge_production_coverage([report], self.repository)

        self.assertEqual(len(hits), 2)


if __name__ == "__main__":
    unittest.main()
