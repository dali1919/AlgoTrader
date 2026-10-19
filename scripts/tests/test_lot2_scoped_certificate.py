"""Scoped evidence may never authorize full Lot 2 or pass missing actual receipts."""
from copy import deepcopy
from pathlib import Path
import sys
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot2_scoped_certificate import assess_receipts


def receipts():
    native = {'IsWindows': True, 'NativeRowsVerified': 54260, 'PrimaryRowsQualified': 27130,
              'OriginalSourceContentHashesPreserved': True, 'FutureKnowledgeRejected': True, 'ProductionCorruptCopyRejected': True, 'ConfiguredJournalMode': 'WAL',
              'NativeBeforeSha256': 'a' * 64, 'NativeAfterSha256': 'a' * 64,
              'NativeVerificationSeconds': 2, 'EndToEndRecoverySeconds': 60}
    services = [{'Service': name, 'Healthy': True, 'AuthenticatedReadSucceeded': True, 'StopMode': 'ForcedProcessTermination'} for name in ('Data', 'Analysis', 'Research', 'Trading')]
    recovery = {'Inventory': ['Risk', 'Macro', 'Equity', 'News', 'Research', 'Aggregation', 'Legacy'],
                'AllReferenceDeploymentDatabasesIncluded': True, 'InitialServices': services, 'RestoredServices': services,
                'RestoreAndStartupSeconds': 58, 'RestoreToolReport': {'DataLossSeconds': 2},
                'ControlledCorruptCopyRejected': True, 'DamagedOriginalUnchanged': True, 'HealthySourceUnchanged': True,
                'ControlledFaultOnly': True, 'CommittedCrashWrites': {'Committed': 3, 'Recovered': 3}}
    financial = {'Accepted': True, 'PriceRows': 27130, 'IntervalsCompared': 54240, 'CalendarDatesCompared': 3942,
                 'CalendarDifferences': [], 'Series': [{'InstrumentId': str(i), 'Series': name, 'Intervals': 2712, 'Accepted': True}
                                                      for i in range(10) for name in ('SplitOnlyIndex', 'GrossReinvestmentIndex')]}
    contract = {'CertificateClass': 'ScopedReferenceDeployment', 'GlobalLot2Certified': False,
                'Recovery': {'MaximumDataLossSeconds': 900, 'MaximumRecoveryIncludingStartupSeconds': 300,
                             'RequiredServices': ['Data', 'Analysis', 'Research', 'Trading']}}
    return contract, native, recovery, financial


class ScopedCertificateTests(unittest.TestCase):
    def test_scoped_receipts_never_authorize_global_certificate(self):
        result = assess_receipts(*receipts(), actual_windows=True)
        self.assertTrue(result['ScopedReleaseEligible'])
        self.assertFalse(result['GlobalLot2Certified'])

    def test_linux_supporting_evidence_cannot_issue_windows_certificate(self):
        result = assess_receipts(*receipts(), actual_windows=False)
        self.assertFalse(result['ScopedReleaseEligible'])

    def test_missing_service_or_inventory_blocks_certificate(self):
        for field in ('InitialServices', 'RestoredServices'):
            args = list(receipts()); args[2][field] = args[2][field][:-1]
            with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)
        args = list(receipts()); args[2]['Inventory'].remove('Risk')
        with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)

    def test_native_change_and_missing_price_oracle_block_certificate(self):
        for field, value in [('NativeAfterSha256', 'b' * 64), ('NativeRowsVerified', 54259), ('FutureKnowledgeRejected', False)]:
            args = list(receipts()); args[1][field] = value
            with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)
        args = list(receipts()); args[3]['PriceRows'] = 27129
        with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)

    def test_recovery_budgets_are_measured_not_only_declared(self):
        for field, value in [('EndToEndRecoverySeconds', 301), ('NativeVerificationSeconds', -1)]:
            args = list(receipts()); args[1][field] = value
            with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)
        args = list(receipts()); args[2]['RestoreToolReport']['DataLossSeconds'] = 901
        with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)

    def test_wrong_scope_and_calendar_discrepancy_block_certificate(self):
        args = list(receipts()); args[0]['GlobalLot2Certified'] = True
        with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)
        args = list(receipts()); args[3]['CalendarDifferences'] = [{'Date': '2025-01-09'}]
        with self.assertRaises(ValueError): assess_receipts(*args, actual_windows=True)


class CommittedCrashReceiptTests(unittest.TestCase):
    def test_missing_or_lost_committed_crash_writes_block_certificate(self):
        for counts in (None, {'Committed': 3, 'Recovered': 2}, {'Committed': 0, 'Recovered': 0}):
            args = list(receipts())
            args[2]['CommittedCrashWrites'] = counts
            with self.assertRaises(ValueError):
                assess_receipts(*args, actual_windows=True)
