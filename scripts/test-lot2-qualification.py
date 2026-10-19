#!/usr/bin/env python3
"""Execute every remaining requirement's qualification contract on synthetic evidence."""
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import unittest


def main():
    repository = Path(__file__).resolve().parents[1]
    sources = ["scripts/lot2_qualification.py", "scripts/qualify-lot2.py", "scripts/test-lot2-qualification.py",
               "scripts/tests/test_lot2_qualification.py", "docs/certification/LOT2_QUALIFICATION_PROFILE.template.json",
               "scripts/lot2_preflight.py", "scripts/tests/test_lot2_preflight.py"]
    spec = importlib.util.spec_from_file_location("qualification_tests", repository / sources[3])
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromModule(module))
    output = repository / "TestResults/Lot2Qualification/engineering.json"
    output.parent.mkdir(parents=True, exist_ok=True)
    contracts = {"DBR-006": "test_lifetimes_compare_every_instrument_against_independent_reference",
                 "DBR-007": "test_membership_compares_effective_intervals_and_rejects_current_survivors",
                 "DBR-015": "test_split_dividend_oracle_requires_retained_sources_and_complete_action_inventory",
                 "DBR-016": "test_split_dividend_oracle_requires_retained_sources_and_complete_action_inventory",
                 "DBR-017": "test_factor_vintages_exclude_future_publication_and_capture_and_retain_corrections",
                 "DBR-018": "test_prices_compare_full_exchange_sessions_and_reject_unresolved_discrepancy",
                 "DBR-023": "test_calendar_compares_all_days_offsets_and_exceptional_closures",
                 "DBR-026": "test_calendar_compares_all_days_offsets_and_exceptional_closures",
                 "DBR-070": "test_recovery_recomputes_database_and_native_hashes_and_includes_startup_in_rto",
                 "DBR-074": "test_incident_preserves_originals_and_retains_unknown_cause_with_missing_log_reasons"}
    output.write_text(json.dumps({"Scope": "Synthetic requirement-specific qualification contracts; no operational certificate",
        "Accepted": result.wasSuccessful() and result.testsRun == 24, "Executed": result.testsRun, "Contracts": contracts,
        "OperationalReleaseAuthorized": False,
        "SourceHashes": {path: hashlib.sha256((repository / path).read_bytes()).hexdigest() for path in sources}}, indent=2) + "\n")
    intake = repository / "TestResults/Lot2Qualification/operational-inputs.json"
    process = subprocess.run([sys.executable, str(repository / sources[1]), str(repository / sources[4]), "--output", str(intake)], capture_output=True, text=True)
    rejected = process.returncode == 1 and json.loads(intake.read_text())["ReleaseEligible"] is False
    return 0 if result.wasSuccessful() and result.testsRun == 24 and rejected else 1


if __name__ == "__main__":
    sys.exit(main())
