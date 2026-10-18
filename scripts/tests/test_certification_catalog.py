import copy
import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from certification_catalog import validate_catalog


class CertificationCatalogTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.repository = Path(__file__).resolve().parents[2]
        path = cls.repository / "tests/Certification/AlgoTrader.Tests.DataCertification/Catalog/certification-requirements.json"
        cls.catalog = json.loads(path.read_text())

    def test_complete_assessment_and_existing_evidence_are_consistent(self):
        self.assertEqual(validate_catalog(self.catalog, self.repository), [])

    def test_duplicate_or_missing_requirement_is_rejected(self):
        catalog = copy.deepcopy(self.catalog)
        catalog["Requirements"][-1] = catalog["Requirements"][0]
        self.assertTrue(validate_catalog(catalog, self.repository))

    def test_verified_requirement_without_execution_is_rejected(self):
        catalog = copy.deepcopy(self.catalog)
        row = next(row for row in catalog["Requirements"] if row["Assessment"] == "VerifiedOffline")
        row["Tests"][0]["Evidence"] = []
        self.assertTrue(validate_catalog(catalog, self.repository))

    def test_wrong_case_count_in_execution_proof_is_rejected(self):
        catalog = copy.deepcopy(self.catalog)
        row = next(row for row in catalog["Requirements"] if row["Assessment"] == "VerifiedOffline")
        row["Tests"][0]["Evidence"][0]["CaseCount"] += 1
        self.assertTrue(validate_catalog(catalog, self.repository))

    def test_changed_evidence_hash_is_rejected(self):
        catalog = copy.deepcopy(self.catalog)
        row = next(row for row in catalog["Requirements"] if row["Assessment"] == "VerifiedOffline")
        row["Tests"][0]["Evidence"][0]["Sha256"] = "0" * 64
        self.assertTrue(validate_catalog(catalog, self.repository))

    def test_nonexistent_test_method_is_rejected(self):
        catalog = copy.deepcopy(self.catalog)
        catalog["Requirements"][0]["Tests"][0]["Method"] = "MissingCertificationMethod"
        self.assertTrue(validate_catalog(catalog, self.repository))

    def test_unresolved_requirement_without_followup_is_rejected(self):
        catalog = copy.deepcopy(self.catalog)
        row = next(row for row in catalog["Requirements"] if row["Assessment"] == "Gap")
        row["GapIds"] = []
        row["NextAction"] = ""
        self.assertTrue(validate_catalog(catalog, self.repository))

    def test_offline_baseline_cannot_grant_release_certification(self):
        catalog = copy.deepcopy(self.catalog)
        catalog["CertificationVerdict"] = "Ready"
        self.assertTrue(validate_catalog(catalog, self.repository))

    def test_production_source_fingerprint_change_is_rejected(self):
        catalog = copy.deepcopy(self.catalog)
        key = next(iter(catalog["SourceHashes"]))
        catalog["SourceHashes"][key] = "0" * 64
        self.assertTrue(validate_catalog(catalog, self.repository))


if __name__ == "__main__":
    unittest.main()
