"""Prevent passing mechanics from being promoted to unsupported financial certification."""
import sys
from pathlib import Path
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot2_certification import assess_requirement


class Lot2PolicyTests(unittest.TestCase):
    def requirement(self, status="VerifiedOffline"):
        return {"Id": "DBR-068", "Assessment": status,
                "Tests": [{"Class": "Example", "Method": "Check", "Evidence": [{"CaseCount": 2}]}]}

    def test_passing_unrun_requirement_becomes_verified_offline(self):
        row = assess_requirement(self.requirement("NotRun"), {("Example", "Check"): [{"Result": "Passed"}, {"Result": "Passed"}]})
        self.assertEqual(row["Assessment"], "VerifiedOffline")
        self.assertEqual(len(row["Evidence"]), 2)

    def test_missing_execution_cannot_reuse_old_passing_proof(self):
        self.assertEqual(assess_requirement(self.requirement(), {})["Assessment"], "NotRun")

    def test_one_failed_parameter_blocks_requirement(self):
        observed = {("Example", "Check"): [{"Result": "Passed"}, {"Result": "Failed"}]}
        self.assertEqual(assess_requirement(self.requirement(), observed)["Assessment"], "Failed")

    def test_missing_parameter_cannot_pass(self):
        observed = {("Example", "Check"): [{"Result": "Passed"}]}
        self.assertEqual(assess_requirement(self.requirement(), observed)["Assessment"], "NotRun")

    def test_passing_partial_mechanics_do_not_close_external_truth_gap(self):
        observed = {("Example", "Check"): [{"Result": "Passed"}, {"Result": "Passed"}]}
        self.assertEqual(assess_requirement(self.requirement("Partial"), observed)["Assessment"], "Partial")

    def test_identity_metadata_gap_closes_only_after_every_mapped_case_passes(self):
        row = self.requirement("Partial")
        row["Id"] = "DBR-004"
        observed = {("Example", "Check"): [{"Result": "Passed"}, {"Result": "Passed"}]}
        self.assertEqual(assess_requirement(row, observed)["Assessment"], "VerifiedOffline")
        self.assertEqual(assess_requirement(row, {})["Assessment"], "NotRun")
        self.assertEqual(assess_requirement(row, {("Example", "Check"): [{"Result": "Passed"}]})["Assessment"], "NotRun")

    def test_empty_test_list_cannot_become_verified(self):
        requirement = self.requirement("Gap")
        requirement["Tests"] = []
        self.assertEqual(assess_requirement(requirement, {})["Assessment"], "Gap")

    def test_skipped_case_blocks_requirement(self):
        observed = {("Example", "Check"): [{"Result": "Passed"}, {"Result": "Skipped"}]}
        self.assertEqual(assess_requirement(self.requirement(), observed)["Assessment"], "Failed")


if __name__ == "__main__":
    unittest.main()
