"""Fail-closed operational scope decision from actual test and coverage receipts."""
from math import isfinite

EXPECTED_IDS = {f"DBR-{index:03d}" for index in
                [*range(57, 65), *range(83, 101), *range(109, 115)]}
CERTIFICATE_ID = "Lot2-HistoricalReconstruction-FixedBasket-CurrentVintage-v1"
INHERITED_CERTIFICATE_SHA256 = "7d6bdd9fa18903a8415444ac6a7ece41475535935420acac1ca14620e5e93b55"


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def assess(contract, receipt):
    require(contract["CertificateClass"] == "ScopedReferenceDeployment"
            and contract["GlobalLot4Certified"] is False,
            "The reference scope cannot grant global certification")
    inherited = receipt["Lot2"]
    require(receipt["InheritedCertificateSha256"] == INHERITED_CERTIFICATE_SHA256,
            "The inherited original Windows receipt has been rewritten or replaced")
    require(contract["InheritedLot2CertificateId"] == CERTIFICATE_ID
            and inherited["CertificateId"] == CERTIFICATE_ID
            and inherited["Verdict"] == "CertifiedForDeclaredReferenceScope"
            and inherited["ScopedReleaseEligible"] is True
            and inherited["GlobalLot2Certified"] is False
            and inherited["FullGlobalReleaseEligible"] is False,
            "The accepted Windows reference certificate is required")
    source = receipt["SourceSha256"]
    require(isinstance(source, str) and len(source) == 64
            and all(character in "0123456789abcdef" for character in source)
            and source == receipt["TestedSourceSha256"],
            "Source differs from the executed test receipt")
    require(receipt["Failed"] == 0 and receipt["Skipped"] == 0,
            "Failed or skipped operational tests cannot certify this scope")
    for field in ("GlobalCoveragePercent", "ChangedCoveragePercent"):
        value = float(receipt[field])
        require(isfinite(value) and 80 <= value <= 100,
                "Both unmodified production coverage gates must pass: " + field)
    requirements = contract["Requirements"]
    require(len(requirements) == 32 and {row["Id"] for row in requirements} == EXPECTED_IDS,
            "Retain the exact 32 original operational requirements")
    passed = set(receipt["PassedTests"])
    required = set()
    for row in requirements:
        disposition = row["Disposition"]
        require(disposition in {"VerifiedByExecutedContract", "InheritedLot2Reference",
                                "OutsideDeclaredReferenceScope"}, "Unapproved scoped disposition")
        if disposition == "OutsideDeclaredReferenceScope":
            require(row["Id"] == "DBR-111" and row.get("Boundary") == "NoArbitraryDocumentFetching",
                    "Only unexercised document fetching may be outside this reference scope")
            continue
        if disposition == "InheritedLot2Reference":
            require(row["Id"] in {"DBR-063", "DBR-114"}, "Unexpected inherited requirement")
            continue
        tests = row["RequiredTests"]
        require(isinstance(tests, list) and len(tests) > 0 and all(
                    any(test == actual or actual.endswith("." + test)
                        or ("." + test + "(") in actual
                        or ("." + test + ".") in actual for actual in passed) for test in tests),
                "Missing executed evidence for " + row["Id"])
        required.update(tests)
    return {"Verdict": "CertifiedForDeclaredReferenceScope", "ScopedReleaseEligible": True,
            "GlobalLot4Certified": False, "FullGlobalReleaseEligible": False,
            "RequirementsAccountedFor": len(requirements), "RequiredTestMethodsPassed": len(required),
            "SourceSha256": source}
