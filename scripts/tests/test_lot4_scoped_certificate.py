"""Adversarial receipt checks for the operational reference scope."""
import importlib.util
from pathlib import Path
import unittest

MODULE = Path(__file__).resolve().parents[1] / "lot4_scoped_certificate.py"
spec = importlib.util.spec_from_file_location("lot4_scoped_certificate", MODULE)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class ScopedOperationalCertificateTests(unittest.TestCase):
    def setUp(self):
        self.contract = {
            "CertificateClass": "ScopedReferenceDeployment",
            "GlobalLot4Certified": False,
            "InheritedLot2CertificateId": "Lot2-HistoricalReconstruction-FixedBasket-CurrentVintage-v1",
            "Requirements": [{"Id": f"DBR-{index:03d}", "Disposition": "VerifiedByExecutedContract",
                              "RequiredTests": ["Suite.RequiredTest"]} for index in
                             [*range(57, 65), *range(83, 101), *range(109, 115)]],
        }
        self.receipt = {
            "SourceSha256": "a" * 64, "TestedSourceSha256": "a" * 64,
            "PassedTests": ["Suite.RequiredTest"], "Failed": 0, "Skipped": 0,
            "GlobalCoveragePercent": 91, "ChangedCoveragePercent": 97,
            "InheritedCertificateSha256": "7d6bdd9fa18903a8415444ac6a7ece41475535935420acac1ca14620e5e93b55",
            "Lot2": {"CertificateId": self.contract["InheritedLot2CertificateId"],
                     "Verdict": "CertifiedForDeclaredReferenceScope", "ScopedReleaseEligible": True,
                     "GlobalLot2Certified": False, "FullGlobalReleaseEligible": False},
        }

    def test_Assess_CompleteReceipts_GrantsOnlyDeclaredScope(self):
        result = module.assess(self.contract, self.receipt)
        self.assertEqual("CertifiedForDeclaredReferenceScope", result["Verdict"])
        self.assertFalse(result["GlobalLot4Certified"])
        self.assertFalse(result["FullGlobalReleaseEligible"])

    def test_Assess_MissingExecutedSecurityTest_Rejects(self):
        self.receipt["PassedTests"] = []
        with self.assertRaises(ValueError):
            module.assess(self.contract, self.receipt)

    def test_Assess_FailingSkippedStaleOrUnderCoveredEvidence_Rejects(self):
        for field, value in (("Failed", 1), ("Skipped", 1), ("SourceSha256", "b" * 64),
                             ("GlobalCoveragePercent", 79.99), ("ChangedCoveragePercent", 79.99),
                             ("GlobalCoveragePercent", float("nan"))):
            with self.subTest(field=field):
                invalid = dict(self.receipt, **{field: value})
                with self.assertRaises(ValueError):
                    module.assess(self.contract, invalid)

    def test_Assess_UnsupportedGlobalOrUnapprovedExclusion_Rejects(self):
        for mutation in (dict(self.contract, GlobalLot4Certified=True),
                         dict(self.contract, Requirements=self.contract["Requirements"][:-1])):
            with self.assertRaises(ValueError):
                module.assess(mutation, self.receipt)
        self.contract["Requirements"][0]["Disposition"] = "Excluded"
        with self.assertRaises(ValueError):
            module.assess(self.contract, self.receipt)

    def test_Assess_InheritedLinuxOrWrongCertificate_Rejects(self):
        for field, value in (("ScopedReleaseEligible", False), ("CertificateId", "unrelated"),
                             ("Verdict", "SupportingLinuxEvidenceOnly")):
            with self.subTest(field=field):
                self.receipt["Lot2"][field] = value
                with self.assertRaises(ValueError):
                    module.assess(self.contract, self.receipt)

    def test_Assess_RewrittenInheritedCertificate_Rejects(self):
        self.receipt["InheritedCertificateSha256"] = "b" * 64
        with self.assertRaises(ValueError):
            module.assess(self.contract, self.receipt)


if __name__ == "__main__":
    unittest.main()
