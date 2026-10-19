import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET

SCRIPT = Path(__file__).resolve().parents[1] / "qualify-quant-supplement.py"
SPEC = importlib.util.spec_from_file_location("quant_supplement", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class QuantSupplementEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.result = self.root / "result.xml"
        baseline = self.root / "docs/certification/QUANT_SUPPLEMENT_BASELINE.json"
        baseline.parent.mkdir(parents=True)
        self.certificate = self.root / "historical.json"
        self.certificate.write_text("immutable")
        baseline.write_text(json.dumps({"PreservedCertificatesSha256": {"historical.json": MODULE.sha256(self.certificate)}}))
        self.source = {"fixture.cs": "known-source"}
        self.receipt = {"SourceSha256": self.source}
        self.capture = patch.object(MODULE, "source_inventory", return_value=self.source)
        self.capture.start()
        self.addCleanup(self.capture.stop)
        self.tree = ET.Element("test-run", result="Passed")
        for method, (_, count) in MODULE.METHODS.items():
            for index in range(count):
                ET.SubElement(self.tree, "test-case", fullname="Fixture." + method + f"({index})", result="Passed")
        self.save()

    def save(self):
        ET.ElementTree(self.tree).write(self.result)

    def qualify(self):
        return MODULE.qualify(self.root, self.receipt, self.result)

    def test_complete_receipt_preserves_global_exclusions(self):
        report = self.qualify()
        self.assertEqual(36, report["MandatoryCases"])
        self.assertFalse(report["GlobalCertificationPromoted"])
        self.assertFalse(report["HistoricalCertificatesModified"])

    def test_missing_case_is_rejected(self):
        self.tree.remove(self.tree[-1])
        self.save()
        with self.assertRaisesRegex(ValueError, "Missing or duplicate"):
            self.qualify()

    def test_duplicate_case_cannot_substitute_missing_parameter(self):
        self.tree[0].set("fullname", self.tree[1].get("fullname"))
        self.save()
        with self.assertRaisesRegex(ValueError, "Missing or duplicate"):
            self.qualify()

    def test_failed_or_skipped_case_is_rejected(self):
        for outcome in ("Failed", "Skipped", "NotExecuted"):
            self.tree[0].set("result", outcome)
            self.save()
            with self.assertRaisesRegex(ValueError, "failed or skipped"):
                self.qualify()

    def test_stale_source_is_rejected(self):
        self.receipt["SourceSha256"] = {"fixture.cs": "old"}
        with self.assertRaisesRegex(ValueError, "Source inventory changed"):
            self.qualify()

    def test_changed_historical_certificate_is_rejected(self):
        self.certificate.write_text("promoted without proof")
        with self.assertRaisesRegex(ValueError, "Historical certificate changed"):
            self.qualify()

    def test_empty_run_is_rejected(self):
        self.tree.clear()
        self.tree.set("result", "Passed")
        self.save()
        with self.assertRaisesRegex(ValueError, "Missing, failed"):
            self.qualify()

    def test_trx_parameterized_definitions_are_counted_separately(self):
        namespace = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"
        def tag(name):
            return "{" + namespace + "}" + name
        self.tree = ET.Element(tag("TestRun"))
        definitions = ET.SubElement(self.tree, tag("TestDefinitions"))
        results = ET.SubElement(self.tree, tag("Results"))
        number = 0
        for method, (_, count) in MODULE.METHODS.items():
            for index in range(count):
                number += 1
                identity = str(number)
                test = ET.SubElement(definitions, tag("UnitTest"), id=identity)
                ET.SubElement(test, tag("TestMethod"), className="Fixture", name=method)
                ET.SubElement(results, tag("UnitTestResult"), testId=identity, testName=method + f"({index})", outcome="Passed")
        summary = ET.SubElement(self.tree, tag("ResultSummary"))
        ET.SubElement(summary, tag("Counters"), total=str(number), passed=str(number))
        self.save()
        self.assertEqual(36, self.qualify()["MandatoryCases"])
        results[0].set("testId", results[1].get("testId"))
        self.save()
        with self.assertRaisesRegex(ValueError, "Missing or duplicate"):
            self.qualify()
