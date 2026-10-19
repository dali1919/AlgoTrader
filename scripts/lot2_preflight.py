"""Inspect an unreviewed evidence package without granting operational approval."""
import copy
from lot2_qualification import EvidencePackage, _require, package_hash, qualify, scope_hash


def preflight(profile, root):
    _require(profile.get("Kind") in {"Operational", "Synthetic"}, "Unsupported evidence profile")
    diagnostic = copy.deepcopy(profile)
    # Synthetic evaluation reuses every requirement check, while the original
    # review, scope, artifact bindings and digests remain untouched.
    diagnostic["Kind"] = "Synthetic"
    package = EvidencePackage(diagnostic, root)
    artifact_issues = []
    for name in sorted(profile["Artifacts"]):
        try:
            package.read(name, decode=False)
        except (ValueError, KeyError, TypeError, AttributeError, OSError) as error:
            artifact_issues.append({"Artifact": name, "Reason": str(error)})
    evaluation = qualify(diagnostic, root)
    review_error = None
    try:
        EvidencePackage(profile, root)
    except (ValueError, KeyError, TypeError, AttributeError, OSError) as error:
        review_error = str(error)
    return {"SchemaVersion": 1, "Mode": "DiagnosticOnly", "Kind": profile["Kind"],
            "ScopeSha256": scope_hash(profile["Scope"]), "PackageSha256": package_hash(profile),
            "ReleaseEligible": False,
            "ReadyForReview": not evaluation["Blockers"] and not artifact_issues,
            "ReviewError": review_error, "Blockers": evaluation["Blockers"],
            "Requirements": evaluation["Requirements"], "ArtifactIssues": artifact_issues,
            "VerifiedArtifactHashes": evaluation["VerifiedArtifactHashes"],
            "Limits": "Diagnostic only. No approval is added or reused. Run qualification on the original exact reviewed operational package to determine release eligibility."}
