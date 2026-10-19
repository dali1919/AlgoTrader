import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


SCRIPT = Path(__file__).resolve().parents[1] / "verify-lot3-certification.py"
SPEC = importlib.util.spec_from_file_location("lot3_qualification", SCRIPT)
MODULE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MODULE)


class Lot3QualificationTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.docs = self.root / "docs/certification"
        self.docs.mkdir(parents=True)
        self.lot2 = {"CertificateId": "accepted-lot2", "Scope": {"TemporalMode": "HistoricalReconstruction"}}
        self.contract = {
            "InheritedCertificateId": "accepted-lot2", "InheritedScope": self.lot2["Scope"],
            "CertificateId": "lot3", "GlobalLot3Certified": False, "FullGlobalReleaseEligible": False,
            "Requirements": [{"Id": f"DBR-{number:03d}", "ScopedDisposition": "MandatorySafetyControl", "Reason": "Required safety behavior"}
                             for number in range(27, 57)],
            "RequiredMethods": ["Required.TemporalTests.TemporalBoundary"], "BoundSourcePaths": ["source.cs"],
            "ExplicitExclusions": ["No strict historical-as-known claim"],
        }
        (self.root / "source.cs").write_text("retained production source", encoding="utf-8")
        self.receipt = self.root / "result.trx"
        self.receipt.write_text('<TestRun><TestDefinitions><UnitTest id="test-1"><TestMethod className="Required.TemporalTests" name="TemporalBoundary" /></UnitTest></TestDefinitions>'
                                '<Results><UnitTestResult testId="test-1" testName="TemporalBoundary(0)" outcome="Passed" /></Results>'
                                '<ResultSummary><Counters total="1" passed="1" /></ResultSummary></TestRun>', encoding="utf-8")
        self.save()

    def save(self):
        (self.docs / "LOT3_SCOPE.json").write_text(json.dumps(self.contract), encoding="utf-8")
        (self.docs / "LOT2_REFERENCE_CERTIFICATION.json").write_text(json.dumps(self.lot2), encoding="utf-8")

    def qualify(self, receipts=None):
        return MODULE.qualify(self.root, [self.receipt] if receipts is None else receipts, MODULE.capture_sources(self.root))

    def test_passing_receipt_binds_contract_source_and_receipt(self):
        result = self.qualify()
        self.assertEqual("CertifiedForDeclaredTemporalSafetyScope", result["Decision"])
        self.assertEqual(MODULE.digest(self.root / "source.cs"), result["SourceSha256"]["source.cs"])
        self.assertFalse(result["GlobalLot3Certified"])

    def test_changed_lot2_scope_rejects_automatic_inheritance(self):
        self.lot2["Scope"] = {"TemporalMode": "StrictObservedAsOf"}
        self.save()
        with self.assertRaisesRegex(ValueError, "Lot 2 scope changed"):
            self.qualify()

    def test_global_claim_rejected(self):
        for field in ("GlobalLot3Certified", "FullGlobalReleaseEligible"):
            with self.subTest(field=field):
                self.contract[field] = True
                self.save()
                with self.assertRaisesRegex(ValueError, "global certification"):
                    self.qualify()
                self.contract[field] = False

    def test_missing_or_duplicate_requirement_rejected(self):
        self.contract["Requirements"][-1] = self.contract["Requirements"][0]
        self.save()
        with self.assertRaisesRegex(ValueError, "30 Lot 3 requirements"):
            self.qualify()

    def test_unreasoned_exclusion_rejected(self):
        self.contract["Requirements"][0]["Reason"] = ""
        self.save()
        with self.assertRaisesRegex(ValueError, "concrete reason"):
            self.qualify()

    def test_mandatory_capture_guard_cannot_be_excluded(self):
        self.contract["Requirements"][0]["ScopedDisposition"] = "OutsideDeclaredCorpus"
        self.save()
        with self.assertRaisesRegex(ValueError, "Mandatory temporal guard"):
            self.qualify()

    def test_source_changed_after_execution_rejected(self):
        baseline = MODULE.capture_sources(self.root)
        (self.root / "source.cs").write_text("changed after tests", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Source changed"):
            MODULE.qualify(self.root, [self.receipt], baseline)

    def test_test_fixture_changed_after_execution_rejected(self):
        fixture = self.root / "tests/Catalog/fixture.json"
        fixture.parent.mkdir(parents=True)
        fixture.write_text('{"price":100}', encoding="utf-8")
        baseline = MODULE.capture_sources(self.root)
        fixture.write_text('{"price":99}', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Source changed"):
            MODULE.qualify(self.root, [self.receipt], baseline)

    def test_missing_pre_execution_source_binding_rejected(self):
        with self.assertRaisesRegex(ValueError, "captured before execution"):
            MODULE.qualify(self.root, [self.receipt])

    def test_missing_method_definition_rejected(self):
        text = self.receipt.read_text(encoding="utf-8").replace('testId="test-1"', 'testId="invented"')
        self.receipt.write_text(text, encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "no matching TRX"):
            self.qualify()

    def test_same_method_name_in_different_class_does_not_satisfy_guard(self):
        text = self.receipt.read_text(encoding="utf-8").replace("Required.TemporalTests", "Unrelated.OtherTests")
        self.receipt.write_text(text, encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Missing mandatory temporal"):
            self.qualify()

    def test_counters_cannot_hide_missing_results(self):
        text = self.receipt.read_text(encoding="utf-8").replace('total="1" passed="1"', 'total="2" passed="2"')
        self.receipt.write_text(text, encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "inventory"):
            self.qualify()

    def test_duplicate_result_cannot_inflate_execution_count(self):
        text = self.receipt.read_text(encoding="utf-8").replace('</Results>', '<UnitTestResult testId="test-1" testName="TemporalBoundary(0)" outcome="Passed" /></Results>')
        text = text.replace('total="1" passed="1"', 'total="2" passed="2"')
        self.receipt.write_text(text, encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            self.qualify()

    def test_no_execution_rejected(self):
        with self.assertRaisesRegex(ValueError, "Fresh execution"):
            self.qualify([])

    def test_missing_method_rejected(self):
        self.contract["RequiredMethods"].append("MissingGuard")
        self.save()
        with self.assertRaisesRegex(ValueError, "MissingGuard"):
            self.qualify()

    def test_failed_skipped_or_empty_execution_rejected(self):
        for total, passed, outcome in (("1", "0", "Failed"), ("2", "1", "Passed"), ("0", "0", "Passed")):
            with self.subTest(total=total, passed=passed, outcome=outcome):
                self.receipt.write_text(f'<TestRun><UnitTestResult testName="TemporalBoundary" outcome="{outcome}" />'
                                        f'<Counters total="{total}" passed="{passed}" /></TestRun>', encoding="utf-8")
                with self.assertRaises(ValueError):
                    self.qualify()

    def test_failed_result_cannot_hide_behind_passing_counters(self):
        self.receipt.write_text('<TestRun><UnitTestResult testName="TemporalBoundary" outcome="Failed" />'
                                '<Counters total="1" passed="1" /></TestRun>', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Nonpassing test"):
            self.qualify()


if __name__ == "__main__":
    unittest.main()
