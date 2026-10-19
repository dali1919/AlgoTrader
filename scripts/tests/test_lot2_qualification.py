"""Exercise the release evidence gate with bounded files and real backup packages."""
from contextlib import closing
import copy
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot2_qualification import REQUIREMENTS, qualify


class Lot2QualificationTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.root = Path(self.directory.name)
        self.profile = {"SchemaVersion": 1, "Kind": "Synthetic", "Scope": {"From": "2020-01-01", "To": "2020-01-02",
                        "Instruments": ["issuer"], "Calendars": ["NYSE"]}, "Artifacts": {}, "Evidence": {}}

    def artifact(self, name, value, independent=False):
        path = self.root / (name + ".json")
        path.write_text(json.dumps(value))
        self.profile["Artifacts"][name] = {"Path": path.name, "Sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
            "Independent": independent, "Publisher": "Synthetic publisher", "Url": "https://example.org/reference",
            "PublishedAtUtc": "2019-12-30T00:00:00Z", "CapturedAtUtc": "2019-12-31T00:00:00Z"}
        return name

    def claim(self, requirement, payload):
        self.profile["Evidence"][requirement] = self.artifact(requirement, payload)

    def result(self, requirement):
        return next(row for row in qualify(self.profile, self.root)["Requirements"] if row["Id"] == requirement)

    def test_absent_evidence_reports_all_ten_blockers_instead_of_passing(self):
        result = qualify(self.profile, self.root)
        self.assertEqual(result["Blockers"], REQUIREMENTS)
        self.assertFalse(result["ReleaseEligible"])
        self.assertTrue(all(row["Status"] == "MissingEvidence" for row in result["Requirements"]))

    def test_operational_scope_requires_review_bound_to_exact_scope_hash(self):
        self.profile["Kind"] = "Operational"
        with self.assertRaises(ValueError):
            qualify(self.profile, self.root)
        self.profile["Review"] = {"ApprovedBy": "reviewer", "ScopeSha256": "a" * 64, "ApprovedAtUtc": "2020-01-03T00:00:00Z"}
        with self.assertRaises(ValueError):
            qualify(self.profile, self.root)

    def test_lifetimes_compare_every_instrument_against_independent_reference(self):
        observed = [{"InstrumentId": "issuer", "TradableFrom": "2020-01-01", "TradableUntil": "2020-01-03", "Symbol": "REUSED"}]
        actual = self.artifact("actual", observed)
        reference = self.artifact("reference", copy.deepcopy(observed), True)
        self.claim("DBR-006", {"Observed": actual, "Reference": reference})
        self.assertEqual(self.result("DBR-006")["Status"], "VerifiedForScope")
        (self.root / "actual.json").write_text("[]")
        self.assertEqual(self.result("DBR-006")["Status"], "Failed")

    def test_membership_compares_effective_intervals_and_rejects_current_survivors(self):
        historical = [{"InstrumentId": "issuer", "From": "2020-01-01", "To": "2020-01-03", "UniverseId": "default"}]
        self.claim("DBR-007", {"Observed": self.artifact("actual", historical),
                              "Reference": self.artifact("reference", historical, True)})
        self.assertEqual(self.result("DBR-007")["Status"], "VerifiedForScope")
        self.artifact("actual", [])
        self.assertEqual(self.result("DBR-007")["Status"], "Failed")

    def test_independent_reference_cannot_be_the_observed_artifact(self):
        key = self.artifact("same", [{"InstrumentId": "issuer"}], True)
        self.claim("DBR-006", {"Observed": key, "Reference": key})
        self.assertEqual(self.result("DBR-006")["Status"], "Failed")

    def test_hash_bound_paths_cannot_escape_or_follow_symlinks_outside_package(self):
        self.claim("DBR-006", {"Observed": "escape", "Reference": "escape"})
        self.profile["Artifacts"]["escape"] = {"Path": "../outside.json", "Sha256": "a" * 64}
        self.assertEqual(self.result("DBR-006")["Status"], "Failed")

    def test_synthetic_evidence_never_issues_an_operational_release_certificate(self):
        self.assertFalse(qualify(self.profile, self.root)["ReleaseEligible"])

    def test_calendar_compares_all_days_offsets_and_exceptional_closures(self):
        days = [{"Date": "2020-01-01", "OpenUtc": None, "CloseUtc": None, "ClosureReason": "Holiday"},
                {"Date": "2020-01-02", "OpenUtc": "2020-01-02T14:30:00Z", "CloseUtc": "2020-01-02T21:00:00Z", "ClosureReason": None}]
        calendar = {"CalendarId": "NYSE", "TimeZoneId": "America/New_York", "Days": days}
        claim = {"Observed": self.artifact("actual", [calendar]), "Reference": self.artifact("reference", [calendar], True)}
        for requirement in ("DBR-023", "DBR-026"):
            self.claim(requirement, claim)
            self.assertEqual(self.result(requirement)["Status"], "VerifiedForScope")
        changed = copy.deepcopy(calendar); changed["Days"][1]["OpenUtc"] = "2020-01-02T13:30:00Z"
        self.artifact("actual", [changed])
        self.assertEqual(self.result("DBR-023")["Status"], "Failed")

    def test_factor_vintages_exclude_future_publication_and_capture_and_retain_corrections(self):
        rows = [{"InstrumentId": "issuer", "VersionId": "quote-v1", "FactorVersionId": "factor-v1",
                 "PublishedAtUtc": "2020-01-01T00:00:00Z", "CapturedAtUtc": "2020-01-01T01:00:00Z",
                 "AdjustedClose": "50"},
                {"InstrumentId": "issuer", "VersionId": "quote-v2", "FactorVersionId": "factor-v2",
                 "PublishedAtUtc": "2020-01-02T00:00:00Z", "CapturedAtUtc": "2020-01-02T01:00:00Z",
                 "AdjustedClose": "49"}]
        self.claim("DBR-017", {"Versions": self.artifact("versions", rows), "CutoffUtc": "2020-01-01T23:00:00Z",
            "KnownByUtc": "2020-01-01T23:00:00Z", "ExpectedEligibleVersionIds": ["quote-v1"],
            "IndependentFactors": self.artifact("factors", rows, True)})
        self.assertEqual(self.result("DBR-017")["Status"], "VerifiedForScope")
        rows[1]["VersionId"] = "quote-v1"
        self.artifact("versions", rows)
        self.assertEqual(self.result("DBR-017")["Status"], "Failed")

    def calendar_claim(self):
        self.profile["Scope"]["InstrumentCalendars"] = {"issuer": "NYSE"}
        days = [{"Date": "2020-01-01", "OpenUtc": None, "CloseUtc": None, "ClosureReason": "Holiday"},
                {"Date": "2020-01-02", "OpenUtc": "2020-01-02T14:30:00Z", "CloseUtc": "2020-01-02T21:00:00Z", "ClosureReason": None}]
        calendar = {"CalendarId": "NYSE", "TimeZoneId": "America/New_York", "Days": days}
        self.claim("DBR-023", {"Observed": self.artifact("calendar-actual", [calendar]),
                               "Reference": self.artifact("calendar-reference", [calendar], True)})

    def test_prices_compare_full_exchange_sessions_and_reject_unresolved_discrepancy(self):
        self.calendar_claim()
        row = {"InstrumentId": "issuer", "Session": "2020-01-02", "Provider": "Independent", "Currency": "USD",
               "BarSize": "1d", "Adjustment": "Raw", "CloseConvention": "ExchangeEndOfDay", "Close": "100"}
        self.claim("DBR-018", {"Observed": self.artifact("prices-actual", [{**row, "Provider": "Observed", "Close": "100.5"}]),
            "Reference": self.artifact("prices-reference", [row], True),
            "ReviewedTolerances": {"issuer": {"AbsoluteTolerance": "0.5", "RelativeTolerance": "0", "ReviewedBy": "fixture-reviewer"}}})
        self.assertEqual(self.result("DBR-018")["Status"], "VerifiedForScope")
        self.artifact("prices-actual", [{**row, "Provider": "Observed", "Close": "101"}])
        self.assertEqual(self.result("DBR-018")["Status"], "Failed")
        self.artifact("prices-actual", [{**row, "Provider": "Observed", "Session": "2020-01-01"}])
        self.artifact("prices-reference", [{**row, "Session": "2020-01-01"}], True)
        self.assertEqual(self.result("DBR-018")["Status"], "Failed")

    def test_split_dividend_oracle_requires_retained_sources_and_complete_action_inventory(self):
        self.calendar_claim()
        raw = self.artifact("raw-capture", {"raw": "provider response"})
        adjusted = self.artifact("adjusted-capture", {"adjusted": "provider response"})
        action = self.artifact("action-capture", {"action": "independent issuer response"}, True)
        for key in (raw, adjusted):
            self.profile["Artifacts"][key].update(PublishedAtUtc="2020-01-02T22:00:00Z", CapturedAtUtc="2020-01-03T00:00:00Z")
        def source(key):
            record = self.profile["Artifacts"][key]
            return {"VersionId": key, "ContentSha256": record["Sha256"], "PublishedAtUtc": record["PublishedAtUtc"], "CapturedAtUtc": record["CapturedAtUtc"]}
        corporate_action = {"ExSession": "2020-01-02", "SplitRatio": "4", "CashPerOldShare": "2", "CashCurrency": "USD",
                            "CashFxToPriceCurrency": "1", "Source": source(action)}
        document = {"Convention": "ReinvestGrossAtEventClose-v1", "InstrumentId": "issuer", "Currency": "USD",
                    "CutoffUtc": "2020-01-04T00:00:00Z", "KnownByUtc": "2020-01-04T00:00:00Z",
                    "AbsoluteTolerance": "0.000001", "RelativeTolerance": "0", "CoverageFrom": "2020-01-01", "CoverageTo": "2020-01-02",
                    "Prices": [{"Session": "2019-12-31", "Close": "100", "AdjustedClose": "25", "Source": source(raw), "AdjustedSource": source(adjusted)},
                               {"Session": "2020-01-02", "Close": "24.5", "AdjustedClose": "25", "Source": source(raw), "AdjustedSource": source(adjusted)}],
                    "Actions": [corporate_action]}
        claim = {"Documents": [self.artifact("return", document)],
                 "IndependentActions": self.artifact("action-inventory", [{"InstrumentId": "issuer", "Actions": [corporate_action]}], True)}
        for requirement in ("DBR-015", "DBR-016"):
            self.claim(requirement, claim)
            self.assertEqual(self.result(requirement)["Status"], "VerifiedForScope")
        document["Prices"][1]["AdjustedClose"] = "26"
        self.artifact("return", document)
        self.assertEqual(self.result("DBR-015")["Status"], "Failed")
        self.artifact("action-inventory", [{"InstrumentId": "issuer", "Actions": []}], True)
        self.assertEqual(self.result("DBR-016")["Status"], "Failed")

    def recovery_claim(self):
        import sqlite3
        from datetime import datetime, timedelta, timezone
        from sqlite_recovery import create_backup, restore_backup
        databases = {}
        for domain in ("Equity", "Macro", "News", "Risk"):
            path = self.root / (domain + ".db")
            with closing(sqlite3.connect(path)) as database, database:
                if domain == "Risk":
                    database.execute("CREATE TABLE market_bar_revisions(id TEXT PRIMARY KEY,data_hash TEXT)")
                    database.execute("INSERT INTO market_bar_revisions VALUES (?,?)", ("native-v1", "a" * 64))
                else:
                    database.execute("CREATE TABLE fixture(id INTEGER PRIMARY KEY,value TEXT)")
                    database.execute("INSERT INTO fixture VALUES (1,'immutable')")
            databases[domain] = str(path)
        create_backup(databases, self.root / "backup", writers_stopped=True)
        result = restore_backup(self.root / "backup", self.root / "restored", recovery_time=datetime.now(timezone.utc),
                                maximum_data_loss=timedelta(minutes=15), maximum_restore_duration=timedelta(seconds=60))
        native = [{"Domain": "Risk", "Kind": "Market", "VersionId": "native-v1", "ContentSha256": "a" * 64}]
        receipt = {"BackupManifestSha256": result["BackupManifestSha256"], "NativeInputsBefore": native, "NativeInputsAfter": native,
                   "ServicesStarted": ["SyntheticService"], "DataLossSeconds": result["DataLossSeconds"],
                   "RestoreSeconds": result["RestoreDurationSeconds"], "StartupSeconds": "0.1", "NativeVerificationSeconds": "0.1"}
        claim = {"BackupDirectory": "backup", "RestoredDirectory": "restored", "RequiredDatabases": list(databases),
                 "RequiredServices": ["SyntheticService"], "Receipt": self.artifact("receipt", receipt),
                 "MaximumDataLossSeconds": "900", "MaximumRecoverySeconds": "60", "ApprovedBy": "fixture-reviewer"}
        self.claim("DBR-070", claim)
        return databases, claim, receipt

    def test_recovery_recomputes_database_and_native_hashes_and_includes_startup_in_rto(self):
        _, claim, receipt = self.recovery_claim()
        self.assertEqual(self.result("DBR-070")["Status"], "VerifiedForScope")
        receipt["StartupSeconds"] = "61"
        self.artifact("receipt", receipt)
        self.assertEqual(self.result("DBR-070")["Status"], "Failed")
        receipt["StartupSeconds"] = "0.1"
        receipt["NativeInputsAfter"][0]["ContentSha256"] = "b" * 64
        self.artifact("receipt", receipt)
        self.assertEqual(self.result("DBR-070")["Status"], "Failed")
        self.assertFalse(qualify(self.profile, self.root)["ReleaseEligible"])

    def test_incident_preserves_originals_and_retains_unknown_cause_with_missing_log_reasons(self):
        from sqlite_recovery import capture_incident
        databases, _, _ = self.recovery_claim()
        with open(databases["Risk"], "r+b") as database:
            database.write(b"CONTROLLED-CORRUPTION")
        capture_incident(databases, self.root / "incident", incident_id="fixture-incident", notes="Controlled injection, not an operational incident", writers_stopped=True)
        self.claim("DBR-074", {"RecoveryEvidence": "DBR-070", "IncidentDirectory": "incident", "UnresolvedTrackingId": "fixture-followup",
            "UnavailableEvidenceReasons": {"Workload": "No real workload in fixture", "HostLogs": "No real host incident", "StorageHealth": "No operational disk involved"}})
        self.assertEqual(self.result("DBR-074")["Status"], "VerifiedForScope")
        original = next((self.root / "incident/originals/Risk").iterdir())
        original.write_bytes(b"changed")
        self.assertEqual(self.result("DBR-074")["Status"], "Failed")

    def test_review_is_bound_to_package_and_scope_not_a_reusable_approval_flag(self):
        from lot2_qualification import scope_hash, package_hash
        self.profile["Kind"] = "Operational"
        self.profile["Review"] = {"ApprovedBy": "reviewer", "ApprovedAtUtc": "2020-01-03T00:00:00Z",
                                  "ScopeSha256": scope_hash(self.profile["Scope"]), "PackageSha256": package_hash(self.profile)}
        self.assertFalse(qualify(self.profile, self.root)["ReleaseEligible"])
        self.profile["Scope"]["To"] = "2020-01-03"
        with self.assertRaises(ValueError):
            qualify(self.profile, self.root)

    def test_cli_unreviewed_operational_profile_emits_rejecting_report(self):
        import subprocess
        self.profile.update(Kind="Operational", Review=None)
        path = self.root / "profile.json"
        path.write_text(json.dumps(self.profile))
        output = self.root / "result.json"
        result = subprocess.run([sys.executable, str(Path(__file__).resolve().parents[1] / "qualify-lot2.py"), str(path),
                                 "--output", str(output)], capture_output=True, text=True)
        self.assertEqual(result.returncode, 1)
        self.assertEqual(json.loads(output.read_text())["Blockers"], REQUIREMENTS)

    def test_malformed_publisher_metadata_is_a_failed_requirement_not_a_crash(self):
        rows = [{"InstrumentId": "issuer", "Symbol": "OLD", "TradableFrom": "2020-01-01", "TradableUntil": None}]
        self.claim("DBR-006", {"Observed": self.artifact("actual", rows), "Reference": self.artifact("reference", rows, True)})
        self.profile["Artifacts"]["reference"]["Publisher"] = None
        self.assertEqual(self.result("DBR-006")["Status"], "Failed")

    def test_future_scope_cannot_be_qualified_as_observed_financial_history(self):
        self.profile["Scope"].update(From="9998-01-01", To="9998-01-02")
        with self.assertRaises(ValueError):
            qualify(self.profile, self.root)

    def test_unmanifested_incident_sidecar_is_rejected(self):
        from sqlite_recovery import capture_incident
        databases, _, _ = self.recovery_claim()
        capture_incident(databases, self.root / "incident", incident_id="fixture-incident", notes="Controlled fixture", writers_stopped=True)
        self.claim("DBR-074", {"RecoveryEvidence": "DBR-070", "IncidentDirectory": "incident", "UnresolvedTrackingId": "fixture-followup",
            "UnavailableEvidenceReasons": {"Workload": "Unavailable fixture", "HostLogs": "Unavailable fixture", "StorageHealth": "Unavailable fixture"}})
        (self.root / "incident/originals/Risk/unmanifested.db-wal").write_bytes(b"untracked sidecar")
        self.assertEqual(self.result("DBR-074")["Status"], "Failed")

    def test_memberships_use_each_original_publication_not_the_later_compilation_date(self):
        source = self.artifact("original-announcement", {"issuer": "announcement"}, True)
        row = {"InstrumentId": "issuer", "UniverseId": "default", "From": "2020-01-01", "To": "2020-01-03", "SourceArtifact": source}
        self.claim("DBR-007", {"Observed": self.artifact("actual", [row]), "Reference": self.artifact("compiled-reference", [row], True)})
        self.profile["Artifacts"]["compiled-reference"].update(PublishedAtUtc="2021-01-01T00:00:00Z", CapturedAtUtc="2021-01-02T00:00:00Z")
        self.assertEqual(self.result("DBR-007")["Status"], "VerifiedForScope")

    def price_claim(self, observed_convention, reference_convention):
        self.calendar_claim()
        row = {"InstrumentId": "issuer", "Session": "2020-01-02", "Provider": "Reference", "Currency": "USD",
               "BarSize": "1d", "Adjustment": "Raw", "Close": "100"}
        reference, actual = dict(row), {**row, "Provider": "Observed"}
        if observed_convention is not None:
            actual["CloseConvention"] = observed_convention
        if reference_convention is not None:
            reference["CloseConvention"] = reference_convention
        self.claim("DBR-018", {"Observed": self.artifact("prices-actual", [actual]),
            "Reference": self.artifact("prices-reference", [reference], True),
            "ReviewedTolerances": {"issuer": {"AbsoluteTolerance": "0.01", "RelativeTolerance": "0.0001", "ReviewedBy": "fixture-reviewer"}}})

    def test_prices_reject_equal_values_with_different_closing_definitions(self):
        self.price_claim("ExchangeEndOfDay", "ConsolidatedDaily")
        self.assertEqual(self.result("DBR-018")["Status"], "Failed")

    def test_prices_reject_missing_or_unknown_closing_definitions(self):
        for convention in (None, "", "Unknown", "MadeUpClose"):
            with self.subTest(convention=convention):
                self.price_claim(convention, convention)
                self.assertEqual(self.result("DBR-018")["Status"], "Failed")

    def test_prices_accept_equal_known_closing_definitions(self):
        for convention in ("ExchangeEndOfDay", "ConsolidatedDaily", "PrimaryExchangeAuction"):
            with self.subTest(convention=convention):
                self.price_claim(convention, convention)
                self.assertEqual(self.result("DBR-018")["Status"], "VerifiedForScope")

    def test_factor_vintages_reject_future_evidence_even_when_both_copies_match(self):
        rows = [{"InstrumentId": "issuer", "VersionId": "future", "FactorVersionId": "future-factor",
                 "PublishedAtUtc": "2099-01-01T00:00:00Z", "CapturedAtUtc": "2099-01-02T00:00:00Z", "AdjustedClose": "50"}]
        self.claim("DBR-017", {"Versions": self.artifact("versions", rows),
            "IndependentFactors": self.artifact("factors", rows, True), "CutoffUtc": "2020-01-02T00:00:00Z",
            "KnownByUtc": "2020-01-02T00:00:00Z", "ExpectedEligibleVersionIds": []})
        self.assertEqual(self.result("DBR-017")["Status"], "Failed")

    def test_operational_review_cannot_be_future_dated(self):
        from lot2_qualification import scope_hash, package_hash
        self.profile.update(Kind="Operational")
        self.profile["Review"] = {"ApprovedBy": "reviewer", "ApprovedAtUtc": "2099-01-01T00:00:00Z",
                                  "ScopeSha256": scope_hash(self.profile["Scope"]), "PackageSha256": package_hash(self.profile)}
        with self.assertRaisesRegex(ValueError, "future"):
            qualify(self.profile, self.root)
