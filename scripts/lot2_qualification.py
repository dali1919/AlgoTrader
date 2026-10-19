"""Scoped Lot 2 evidence verification. Synthetic packages can never authorize release.

The package review establishes source authority and inventory completeness; this
module verifies retained bytes and recomputes comparisons, rather than trusting a
claim's Accepted flag. No command from an evidence document is executed.
"""
from datetime import date, datetime, timedelta, timezone
from decimal import Decimal
import hashlib
import json
from pathlib import Path
import sqlite3
from urllib.parse import urlparse
from zoneinfo import ZoneInfo
from market_return_reference import verify_return_reference, _instant, _number

REQUIREMENTS = [f"DBR-{number:03}" for number in (6, 7, 15, 16, 17, 18, 23, 26, 70, 74)]


def _require(condition, message):
    if not condition:
        raise ValueError(message)


def package_hash(profile):
    return scope_hash({key: value for key, value in profile.items() if key != "Review"})


def scope_hash(scope):
    return hashlib.sha256(json.dumps(scope, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


class EvidencePackage:
    def __init__(self, profile, root):
        self.profile, self.root, self.used = profile, Path(root).resolve(), {}
        self.scope = profile["Scope"]
        self.start, self.end = date.fromisoformat(self.scope["From"]), date.fromisoformat(self.scope["To"])
        _require(self.start <= self.end <= datetime.now(timezone.utc).date() and (self.end - self.start).days <= 37000, "Invalid bounded qualification window")
        self.instruments = set(self.scope["Instruments"])
        _require(0 < len(self.instruments) <= 500 and len(self.instruments) == len(self.scope["Instruments"]), "Invalid instrument inventory")
        _require(profile["SchemaVersion"] == 1 and profile["Kind"] in {"Synthetic", "Operational"}, "Unsupported evidence profile")
        if profile["Kind"] == "Operational":
            review = profile.get("Review") or {}
            _require(isinstance(review.get("ApprovedBy"), str) and bool(review["ApprovedBy"].strip()) and review.get("ScopeSha256") == scope_hash(self.scope)
                     and review.get("PackageSha256") == package_hash(profile), "Operational scope requires an exact reviewed scope hash")
            _require(_instant(review.get("ApprovedAtUtc")) <= datetime.now(timezone.utc), "Operational review cannot be future dated")

    def path(self, relative):
        path = (self.root / relative).resolve()
        _require(not Path(relative).is_absolute() and path.is_relative_to(self.root), "Evidence path escapes package")
        return path

    def read(self, artifact, independent=False, decode=True):
        record = self.profile["Artifacts"][artifact]
        path = self.path(record["Path"])
        if not path.is_file():
            raise FileNotFoundError("Missing artifact: " + record["Path"])
        _require(not decode or path.stat().st_size <= 16 * 1024 * 1024, "Evidence JSON exceeds 16 MiB")
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        _require(digest == record["Sha256"], "Evidence checksum mismatch: " + artifact)
        if independent:
            uri = urlparse(record["Url"])
            _require(record["Independent"] is True and bool(record["Publisher"].strip())
                     and uri.scheme == "https" and uri.hostname and not uri.username, "Independent publisher provenance is required")
            _require(_instant(record["PublishedAtUtc"]) <= _instant(record["CapturedAtUtc"]) <= datetime.now(timezone.utc), "Reference capture predates publication")
        self.used[record["Path"]] = digest
        return json.loads(path.read_bytes()) if decode else None

    def pair(self, claim):
        _require(claim["Observed"] != claim["Reference"], "Observed and independent reference artifacts must differ")
        observed, reference = self.read(claim["Observed"]), self.read(claim["Reference"], True)
        # Independent archives may contain identical normalized facts; distinct retained capture paths are required.
        _require(self.profile["Artifacts"][claim["Observed"]]["Path"] != self.profile["Artifacts"][claim["Reference"]]["Path"], "A source cannot serve as its own independent reference")
        return observed, reference

    def inventory(self, rows, field="InstrumentId"):
        _require({row[field] for row in rows} == self.instruments, "Evidence does not cover the exact declared instrument inventory")

    def lifetimes(self, claim):
        observed, reference = self.pair(claim)
        self.inventory(observed); self.inventory(reference)
        fields = ("InstrumentId", "Symbol", "TradableFrom", "TradableUntil")
        def normalized(rows):
            result = []
            for row in rows:
                first = date.fromisoformat(row["TradableFrom"])
                last = date.fromisoformat(row["TradableUntil"]) if row["TradableUntil"] else date.max
                _require(first < last and row["Symbol"].strip(), "Invalid independently declared tradable lifetime")
                result.append(tuple(row[field] for field in fields))
            _require(len(set(result)) == len(result), "Duplicate lifecycle evidence")
            return sorted(result, key=str)
        _require(normalized(observed) == normalized(reference), "Listing/delisting or ticker identity disagrees with reference")

    def memberships(self, claim):
        observed, reference = self.pair(claim)
        self.inventory(observed); self.inventory(reference)
        def normalized(rows):
            result = {}
            for row in sorted(rows, key=lambda item: item["From"]):
                first = max(self.start, date.fromisoformat(row["From"]))
                last = min(self.end + timedelta(days=1), date.fromisoformat(row["To"]) if row["To"] else date.max)
                if first >= last:
                    continue
                key = row["InstrumentId"], row["UniverseId"]
                periods = result.setdefault(key, [])
                if periods and first <= periods[-1][1]:
                    _require(first == periods[-1][1], "Overlapping membership evidence")
                    periods[-1] = periods[-1][0], last
                else:
                    periods.append((first, last))
            return result
        _require(normalized(observed) == normalized(reference), "Historical membership differs from independently retained intervals")
        mode = self.scope.get("TemporalMode", "StrictObservedAsOf")
        _require(mode in {"StrictObservedAsOf", "HistoricalReconstruction"}, "Explicit supported temporal mode is required")
        for row in reference:
            source = row.get("SourceArtifact", claim["Reference"])
            self.read(source, independent=True, decode=False)
            record = self.profile["Artifacts"][source]
            effective = _instant(row.get("EffectiveAtUtc", row["From"] + "T00:00:00Z"))
            _require(_instant(record["PublishedAtUtc"]) <= effective, "Membership source was published after effective membership")
            if mode == "StrictObservedAsOf":
                _require(_instant(record["CapturedAtUtc"]) <= effective, "Strict historical membership was not observed by its effective instant")

    def expected_sessions(self):
        artifact = self.profile["Evidence"].get("DBR-023")
        if artifact is None:
            raise FileNotFoundError("Price/return completeness requires the independently qualified exchange calendar")
        claim = self.read(artifact)
        self.calendars(claim)
        calendars = {row["CalendarId"]: row for row in self.read(claim["Reference"], True)}
        mapping = self.scope["InstrumentCalendars"]
        _require(set(mapping) == self.instruments, "Every instrument requires an explicit exchange calendar")
        return {instrument: {row["Date"] for row in calendars[mapping[instrument]]["Days"] if row["OpenUtc"] is not None}
                for instrument in self.instruments}

    def returns(self, claim, requirement):
        expected_sessions = self.expected_sessions()
        documents = [self.read(artifact) for artifact in claim["Documents"]]
        self.inventory(documents)
        actions = self.read(claim["IndependentActions"], True)
        self.inventory(actions)
        expected = {row["InstrumentId"]: row["Actions"] for row in actions}
        for document in documents:
            _require(document["CoverageFrom"] == self.scope["From"] and document["CoverageTo"] == self.scope["To"], "Financial reference scope is incomplete")
            sessions = {row["Session"] for row in document["Prices"] if self.scope["From"] <= row["Session"] <= self.scope["To"]}
            _require(sessions == expected_sessions[document["InstrumentId"]], "Return prices omit or add exchange sessions in the reviewed window")
            _require(document["Actions"] == expected[document["InstrumentId"]], "Return oracle omits or changes independent corporate actions")
            for row in document["Prices"]:
                for field in ("Source", "AdjustedSource"):
                    self.source(row[field])
            for action in document["Actions"]:
                self.source(action["Source"], independent=True)
                if "FxSource" in action:
                    self.source(action["FxSource"], independent=True)
            _require(verify_return_reference(document)["Accepted"], "Adjusted economic return differs from the independent oracle")
            if requirement == "DBR-015":
                _require(any(_number(row["SplitRatio"], positive=True) != 1 for row in document["Actions"])
                         or document.get("NoSplitsInReviewedWindow") is True, "Explicit complete split inventory is required")
            else:
                _require(any(_number(row["CashPerOldShare"]) > 0 for row in document["Actions"])
                         or document.get("NoDividendsInReviewedWindow") is True, "Explicit complete dividend inventory is required")

    def source(self, source, independent=False):
        matches = [key for key, value in self.profile["Artifacts"].items() if value["Sha256"] == source["ContentSha256"]]
        _require(len(matches) == 1, "Financial source hash must bind exactly one retained artifact")
        _require(_instant(source["PublishedAtUtc"]) <= _instant(source["CapturedAtUtc"]) <= datetime.now(timezone.utc), "Source publication/capture cannot be future evidence")
        self.read(matches[0], independent, decode=False)
        record = self.profile["Artifacts"][matches[0]]
        _require(_instant(source["PublishedAtUtc"]) == _instant(record["PublishedAtUtc"])
                 and _instant(source["CapturedAtUtc"]) == _instant(record["CapturedAtUtc"]), "Source timestamp differs from retained capture metadata")

    def vintages(self, claim):
        rows, reference = self.read(claim["Versions"]), self.read(claim["IndependentFactors"], True)
        self.inventory(rows); self.inventory(reference)
        _require(len({row["VersionId"] for row in rows}) == len(rows), "Adjusted revisions were overwritten or duplicated")
        _require(rows == reference, "Adjusted vintages differ from independently retained factor evidence")
        cutoff, known = _instant(claim["CutoffUtc"]), _instant(claim["KnownByUtc"])
        eligible = []
        for row in rows:
            published, captured = _instant(row["PublishedAtUtc"]), _instant(row["CapturedAtUtc"])
            _require(published <= captured <= datetime.now(timezone.utc) and row["FactorVersionId"].strip(), "Invalid or future factor chronology/version")
            _number(row["AdjustedClose"], positive=True)
            if published <= cutoff and captured <= known:
                eligible.append(row["VersionId"])
        _require(sorted(eligible) == sorted(claim["ExpectedEligibleVersionIds"]), "Future factor eligibility differs from the independent expected vintage set")

    def prices(self, claim):
        actual, reference = self.pair(claim)
        self.inventory(actual); self.inventory(reference)
        expected_sessions = self.expected_sessions()
        def indexed(rows):
            result = {(row["InstrumentId"], row["Session"]): row for row in rows}
            _require(len(result) == len(rows), "Ambiguous duplicate aligned price observation")
            return result
        left, right = indexed(actual), indexed(reference)
        expected_keys = {(instrument, session) for instrument, sessions in expected_sessions.items() for session in sessions}
        _require(left.keys() == right.keys() == expected_keys, "Provider evidence has missing or unaligned exchange sessions")
        tolerances = claim["ReviewedTolerances"]
        _require(set(tolerances) == self.instruments, "Reviewed per-instrument tolerances are required")
        for key, expected in right.items():
            observed = left[key]; policy = tolerances[key[0]]
            _require(policy["ReviewedBy"].strip() and observed["Provider"] != expected["Provider"], "Independent providers and reviewed tolerances are required")
            convention = observed.get("CloseConvention")
            _require(convention in {"ConsolidatedDaily", "ExchangeEndOfDay", "PrimaryExchangeAuction"}
                     and convention == expected.get("CloseConvention"), "Missing, unknown or incomparable closing definitions")
            _require((observed["Currency"], observed["BarSize"], observed["Adjustment"]) ==
                     (expected["Currency"], expected["BarSize"], expected["Adjustment"]), "Incomparable price conventions")
            value, actual_value = _number(expected["Close"], positive=True), _number(observed["Close"], positive=True)
            allowance = _number(policy["AbsoluteTolerance"]) + _number(policy["RelativeTolerance"]) * abs(value)
            _require(abs(actual_value - value) <= allowance, "Unresolved cross-provider price discrepancy")

    def calendars(self, claim):
        actual, reference = self.pair(claim)
        _require({row["CalendarId"] for row in actual} == set(self.scope["Calendars"])
                 == {row["CalendarId"] for row in reference}, "Incomplete exchange inventory")
        expected_days = {self.start + timedelta(days=number) for number in range((self.end - self.start).days + 1)}
        def normalized(calendars):
            result = {}
            for calendar in calendars:
                zone = ZoneInfo(calendar["TimeZoneId"])
                _require(len(calendar["Days"]) == len(expected_days)
                         and {date.fromisoformat(row["Date"]) for row in calendar["Days"]} == expected_days, "Calendar must explicitly cover every date, including exceptional closures")
                rows = []
                for day in calendar["Days"]:
                    first, last = day["OpenUtc"], day["CloseUtc"]
                    if first is None and last is None:
                        _require(bool(day["ClosureReason"]), "Closure reason is required")
                        rows.append((day["Date"], None, None, day["ClosureReason"]))
                    else:
                        first, last = _instant(first), _instant(last)
                        _require(first < last and not day["ClosureReason"] and first.astimezone(zone).date().isoformat() == day["Date"]
                                 == last.astimezone(zone).date().isoformat(), "Invalid exchange-local session instants")
                        rows.append((day["Date"], first, last, None))
                _require(calendar["CalendarId"] not in result, "Duplicate calendar version in scope")
                result[calendar["CalendarId"]] = calendar["TimeZoneId"], sorted(rows)
            return result
        _require(normalized(actual) == normalized(reference), "Exchange calendar/DST/exceptional closure differs from independent reference")

    def recovery(self, claim):
        from sqlite_recovery import _read_manifest, _connect, _inspect
        from contextlib import closing
        backup = self.path(claim["BackupDirectory"])
        manifest = _read_manifest(backup)
        restored = self.path(claim["RestoredDirectory"])
        for domain, expected in manifest["Databases"].items():
            path = restored / expected["File"]
            _require(path.resolve().is_relative_to(restored.resolve()), "Restored database escapes recovery directory")
            with closing(_connect(path, readonly=True)) as connection:
                _require(_inspect(connection) == {key: value for key, value in expected.items() if key != "File"}, "Restored database differs from the immutable backup")
        for relative, expected in manifest["Files"].items():
            if relative.startswith("content/"):
                path = restored / relative
                _require(path.resolve().is_relative_to(restored.resolve()) and hashlib.sha256(path.read_bytes()).hexdigest() == expected["Sha256"], "Restored external input differs from backup")
        _require(bool(claim["RequiredServices"]) and len(set(claim["RequiredServices"])) == len(claim["RequiredServices"]), "Recovery must declare distinct nonempty services")
        receipt = self.read(claim["Receipt"])
        _require(set(claim["RequiredDatabases"]) == set(manifest["Databases"]), "Deployed inventory differs from recovery package")
        _require(receipt["BackupManifestSha256"] == hashlib.sha256((backup / "manifest.json").read_bytes()).hexdigest(), "Startup/native verification receipt belongs to another backup")
        _require(receipt["NativeInputsBefore"] == receipt["NativeInputsAfter"] and len(receipt["NativeInputsBefore"]) > 0, "Required immutable native inputs changed or were not verified")
        tables = {"Market": ("Risk", "market_bar_revisions", "data_hash"),
                  "Macro": ("Macro", "macro_source_versions", "content_hash"),
                  "Filing": ("Equity", "equity_filing_versions", "content_hash"),
                  "News": ("News", "news_event_versions", "content_hash")}
        for source in receipt["NativeInputsAfter"]:
            if source["Kind"] == "Capture":
                domain, table, column = source["Domain"], "document_fetch_captures", "content_hash"
            else:
                domain, table, column = tables[source["Kind"]]
                _require(source["Domain"] == domain, "Native input belongs to a different specialist")
            with closing(_connect(restored / manifest["Databases"][domain]["File"], readonly=True)) as connection:
                observed = connection.execute(f'SELECT "{column}" FROM "{table}" WHERE id=?', (source["VersionId"],)).fetchone()
            _require(observed is not None and observed[0] == source["ContentSha256"], "Native input identity/hash is absent from restored stores")
        _require(set(receipt["ServicesStarted"]) == set(claim["RequiredServices"]), "Not every declared service restarted")
        _require(_number(receipt["DataLossSeconds"]) <= _number(claim["MaximumDataLossSeconds"])
                 and sum(_number(receipt[key]) for key in ("RestoreSeconds", "StartupSeconds", "NativeVerificationSeconds")) <= _number(claim["MaximumRecoverySeconds"]), "End-to-end declared RPO/RTO was exceeded")
        _require(bool(claim["ApprovedBy"].strip()), "Production recovery budgets require explicit approval")

    def incident(self, claim):
        self.recovery(self.read(claim["RecoveryEvidence"]))
        directory = self.path(claim["IncidentDirectory"])
        data = (directory / "manifest.json").read_bytes()
        digest = hashlib.sha256(data).hexdigest()
        _require((directory / "manifest.sha256").read_text().strip() == digest, "Incident manifest checksum mismatch")
        incident = json.loads(data)
        actual_files = {path.relative_to(directory).as_posix() for path in directory.rglob("*") if path.is_file()}
        _require(actual_files == set(incident["Files"]) | {"manifest.json", "manifest.sha256"}, "Unexpected or missing incident sidecar/file")
        _require(incident["Kind"] == "IncidentEvidence" and incident["AutomaticRepairPerformed"] is False
                 and incident["RootCause"].strip() and incident["IncidentId"].strip(), "Incident originals/cause disposition is incomplete")
        _require(bool(incident["Files"]) and any(path.startswith("originals/") for path in incident["Files"]), "No forensic originals were retained")
        for relative, expected in incident["Files"].items():
            path = (directory / relative).resolve()
            _require(path.is_relative_to(directory.resolve()) and path.stat().st_size == expected["Bytes"]
                     and hashlib.sha256(path.read_bytes()).hexdigest() == expected["Sha256"], "Forensic original was altered or is absent")
        for key in ("Workload", "HostLogs", "StorageHealth"):
            if key in claim:
                self.read(claim[key])
            else:
                _require(bool(claim["UnavailableEvidenceReasons"][key].strip()), "Unavailable incident evidence must be stated explicitly")
        if incident["RootCause"] == "Unresolved":
            _require(bool(claim["UnresolvedTrackingId"].strip()), "Unknown root cause requires retained follow-up tracking")


def qualify(profile, root):
    package = EvidencePackage(profile, root)
    rows = []
    handlers = {"DBR-006": package.lifetimes, "DBR-007": package.memberships, "DBR-017": package.vintages,
                "DBR-018": package.prices, "DBR-023": package.calendars, "DBR-026": package.calendars,
                "DBR-070": package.recovery, "DBR-074": package.incident}
    for requirement in REQUIREMENTS:
        artifact = profile["Evidence"].get(requirement)
        try:
            if artifact is None:
                raise FileNotFoundError("No evidence package bound to " + requirement)
            claim = package.read(artifact)
            if requirement in {"DBR-015", "DBR-016"}:
                package.returns(claim, requirement)
            else:
                handlers[requirement](claim)
            status, reason = "VerifiedForScope", "Retained bytes and requirement-specific comparisons passed"
        except FileNotFoundError as error:
            status, reason = "MissingEvidence", str(error)
        except (ValueError, KeyError, TypeError, AttributeError, OSError, ArithmeticError, sqlite3.Error) as error:
            status, reason = "Failed", str(error)
        rows.append({"Id": requirement, "Status": status, "Reason": reason})
    blockers = [row["Id"] for row in rows if row["Status"] != "VerifiedForScope"]
    return {"SchemaVersion": 1, "Kind": profile["Kind"], "ScopeSha256": scope_hash(package.scope),
            "ReleaseEligible": profile["Kind"] == "Operational" and not blockers,
            "Blockers": blockers, "Requirements": rows, "VerifiedArtifactHashes": package.used,
            "Limits": "Qualification covers only the reviewed declared scope. Source authority, deployed inventory completeness and receipt authenticity are review inputs; synthetic evidence never authorizes release."}
