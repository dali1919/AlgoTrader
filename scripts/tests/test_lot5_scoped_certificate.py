import copy
import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lot5_scoped_certificate import assess


class Lot5PolicyTests(unittest.TestCase):
    def inputs(self):
        root = Path(__file__).resolve().parents[2]
        contract = json.loads((root / 'docs/certification/LOT5_SCOPE.json').read_text())
        lot2 = json.loads((root / 'docs/certification/evidence/lot4/inherited/certificate.json').read_text())
        evidence = {'SourceBefore': {'source': 'A'}, 'SourceAfter': {'source': 'A'}, 'Lot2': lot2,
                    'Temporal': {'Decision': 'CertifiedForDeclaredTemporalSafetyScope', 'GlobalLot3Certified': False},
                    'Operational': {'Verdict': 'CertifiedForDeclaredReferenceScope', 'ScopedReleaseEligible': True,
                                    'GlobalLot4Certified': False},
                    'Methods': contract['RequiredMethods'], 'Oracle': {'Accepted': True, 'ComparedSeriesPoints': 54260,
                        'Windows': [{'Symbol': symbol, 'Window': window['Id'], 'Rows': 1, 'DatasetSha256': 'A' * 64}
                                    for symbol in contract['Scope']['Symbols'] for window in contract['Windows']]},
                    'Portable': {'Accepted': True, 'SourceFamilies': ['document', 'macro', 'market'],
                                 'FeatureRows': 1, 'ArchiveSha256': 'A' * 64, 'FeaturePayloadSha256': 'B' * 64},
                    'GlobalCoveragePercent': 91, 'ChangedCoveragePercent': 93}
        return contract, evidence

    def test_complete_declared_scope_keeps_global_and_execution_claims_false(self):
        result = assess(*self.inputs())

        self.assertEqual(result['Decision'], 'CertifiedForDeclaredResearchDataScope')
        self.assertEqual(result['RequirementsAccountedFor'], 18)
        self.assertFalse(result['FullGlobalReleaseEligible'])
        self.assertFalse(result['ExecutionReady'])

    def test_missing_or_changed_scope_evidence_never_certifies(self):
        for defect in ('empty-source', 'stale-source', 'lot2', 'scope', 'temporal', 'operational', 'method',
                       'oracle', 'count', 'window', 'duplicate-window', 'coverage', 'changed-coverage',
                       'global', 'execution', 'requirement', 'duplicate-requirement', 'exclusion', 'weaken-methods',
                       'infinite-coverage', 'impossible-coverage', 'portable'):
            with self.subTest(defect=defect):
                contract, evidence = self.inputs()
                if defect == 'empty-source': evidence['SourceBefore'] = evidence['SourceAfter'] = {}
                elif defect == 'stale-source': evidence['SourceAfter']['source'] = 'B'
                elif defect == 'lot2': evidence['Lot2']['ScopedReleaseEligible'] = False
                elif defect == 'scope': contract['Scope']['TemporalMode'] = 'StrictObservedAsOf'
                elif defect == 'temporal': evidence['Temporal']['Decision'] = 'NotCertified'
                elif defect == 'operational': evidence['Operational']['ScopedReleaseEligible'] = False
                elif defect == 'method': evidence['Methods'] = evidence['Methods'][1:]
                elif defect == 'oracle': evidence['Oracle']['Accepted'] = False
                elif defect == 'count': evidence['Oracle']['ComparedSeriesPoints'] = 1
                elif defect == 'window': evidence['Oracle']['Windows'].pop()
                elif defect == 'duplicate-window': evidence['Oracle']['Windows'][-1] = copy.deepcopy(evidence['Oracle']['Windows'][0])
                elif defect == 'coverage': evidence['GlobalCoveragePercent'] = 79.9
                elif defect == 'changed-coverage': evidence['ChangedCoveragePercent'] = 79.9
                elif defect == 'infinite-coverage': evidence['GlobalCoveragePercent'] = float('inf')
                elif defect == 'impossible-coverage': evidence['ChangedCoveragePercent'] = 101
                elif defect == 'portable': evidence['Portable']['Accepted'] = False
                elif defect == 'global': contract['FullGlobalReleaseEligible'] = True
                elif defect == 'execution': contract['ExecutionReady'] = True
                elif defect == 'requirement': contract['Requirements'].pop()
                elif defect == 'duplicate-requirement': contract['Requirements'][-1] = copy.deepcopy(contract['Requirements'][0])
                elif defect == 'exclusion': contract['Requirements'][0]['Disposition'] = 'OutsideDeclaredPeriod'
                else: contract['RequiredMethods'] = contract['RequiredMethods'][1:]; evidence['Methods'] = contract['RequiredMethods']

                with self.assertRaises(ValueError): assess(contract, evidence)
