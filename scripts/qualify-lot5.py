#!/usr/bin/env python3
"""Issue the final declared research-data dossier from current source and actual receipts."""
import argparse
from decimal import Decimal
import gzip
import hashlib
import json
from pathlib import Path
import runpy
import xml.etree.ElementTree as ET

from lot5_research_oracle import verify_series, verify_portable_archive
from lot5_scoped_certificate import assess, require

HERE = Path(__file__).resolve().parent
TEMPORAL = runpy.run_path(str(HERE / 'verify-lot3-certification.py'))
OPERATIONAL = runpy.run_path(str(HERE / 'qualify-lot4-reference.py'))


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def capture_sources(root):
    sources = TEMPORAL['capture_sources'](root)
    for path in ('docs/certification/LOT5_SCOPE.json', 'docs/certification/LOT4_REFERENCE_CERTIFICATION.json',
                 'docs/certification/evidence/lot4/inherited/certificate.json',
                 'docs/certification/evidence/lot2/scoped-reference-deployment/corpus/manifest.json',
                 'docs/certification/evidence/lot2/scoped-reference-deployment/corpus/retained-corpus.json.gz'):
        sources[path] = sha(root / path)
    return dict(sorted(sources.items()))


def verify_frozen_market(root, production_path, contract):
    folder = root / 'docs/certification/evidence/lot2/scoped-reference-deployment/corpus'
    manifest = json.loads((folder / 'manifest.json').read_text())
    compressed = folder / 'retained-corpus.json.gz'
    require(sha(compressed) == manifest['CompressedSha256'], 'Frozen compressed capture changed')
    payload = gzip.decompress(compressed.read_bytes())
    require(hashlib.sha256(payload).hexdigest() == manifest['UncompressedSha256'], 'Frozen native payload changed')
    corpus = json.loads(payload, parse_float=Decimal)
    require(len(corpus['MarketRows']) == manifest['MarketRows'] == 54260, 'The retained native inventory changed')
    instruments = corpus['Configuration']['Instruments']
    actual = json.loads(production_path.read_text(), parse_float=Decimal)
    require({(row['InstrumentId'], row['Symbol']) for row in actual}
            == {(row['InstrumentId'], row['Symbol']) for row in instruments}, 'Native catalog identity changed')
    require(all(len(row['Prices']) == 2713 for row in actual), 'Expected full 2713-session input per instrument')
    return verify_series(corpus, actual, contract['Scope'], contract['Windows'])


def qualify(root, before, receipts, coverage_path, operational_path):
    after = capture_sources(root)
    require(before and before == after, 'Source changed after execution; rerun the entire campaign')
    contract = json.loads((root / 'docs/certification/LOT5_SCOPE.json').read_text())
    temporal = TEMPORAL['qualify'](root, receipts, TEMPORAL['capture_sources'](root))
    # Temporal qualification above strictly verifies result inventories, counters and FQN definitions.
    methods = set()
    for receipt in receipts:
        for definition in ET.parse(receipt).findall('.//{*}TestDefinitions/{*}UnitTest'):
            method = definition.find('{*}TestMethod')
            methods.add(method.get('className').split(',', 1)[0] + '.' + method.get('name').split('(', 1)[0])
    inherited_path = root / 'docs/certification/evidence/lot4/inherited/certificate.json'
    inherited = json.loads(inherited_path.read_bytes())
    log = coverage_path.read_text()
    global_coverage = OPERATIONAL['coverage_percent'](log, 'Solution line coverage')
    changed_coverage = OPERATIONAL['coverage_percent'](log, 'Changed C# line coverage')
    passed, failed, skipped = OPERATIONAL['read_tests'](receipts)
    source = OPERATIONAL['source_hash'](root)
    expected_receipt = {'SourceSha256': source, 'TestedSourceSha256': source, 'PassedTests': passed,
                        'Failed': failed, 'Skipped': skipped, 'GlobalCoveragePercent': global_coverage,
                        'ChangedCoveragePercent': changed_coverage, 'InheritedCertificateSha256': sha(inherited_path), 'Lot2': inherited}
    operational_contract = json.loads((root / 'docs/certification/LOT4_REFERENCE_CERTIFICATION.json').read_text())
    operational = OPERATIONAL['assess'](operational_contract, expected_receipt)
    stored_operational = json.loads(operational_path.read_text())
    require(stored_operational['ExecutedReceipt'] == expected_receipt
            and all(stored_operational[key] == value for key, value in operational.items()),
            'Operational certificate does not match the current source and actual receipts')
    series_path = root / 'TestResults/Lot5/production-series.json'
    oracle = verify_frozen_market(root, series_path, contract)
    portable = verify_portable_archive((root / 'TestResults/Lot5/portable-archive.json').read_text())
    evidence = {'SourceBefore': before, 'SourceAfter': after, 'Methods': sorted(methods), 'Lot2': inherited,
                'Temporal': temporal, 'Operational': operational, 'Oracle': oracle, 'Portable': portable,
                'GlobalCoveragePercent': global_coverage, 'ChangedCoveragePercent': changed_coverage}
    decision = assess(contract, evidence)
    return {**decision, 'CertificateId': contract['CertificateId'], 'Scope': contract['Scope'],
            'ContractSha256': sha(root / 'docs/certification/LOT5_SCOPE.json'),
            'PreExecutionSourceSha256': before, 'ExecutionReceiptSha256': {str(path): sha(path) for path in receipts},
            'CoverageLogSha256': sha(coverage_path), 'ProductionSeriesSha256': sha(series_path),
            'InheritedLot2CertificateSha256': sha(inherited_path), 'TemporalQualification': temporal,
            'OperationalQualification': operational, 'IndependentResearchOracle': oracle, 'IndependentPortableArchive': portable,
            'Requirements': contract['Requirements']}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--root', type=Path, default=HERE.parent)
    parser.add_argument('--capture-source', type=Path)
    parser.add_argument('--source-receipt', type=Path)
    parser.add_argument('--trx', type=Path, action='append')
    parser.add_argument('--coverage-log', type=Path)
    parser.add_argument('--operational-certificate', type=Path)
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    if args.capture_source:
        args.capture_source.parent.mkdir(parents=True, exist_ok=True)
        args.capture_source.write_text(json.dumps(capture_sources(args.root), indent=2) + '\n')
        return
    if not all((args.source_receipt, args.trx, args.coverage_log, args.operational_certificate, args.output)):
        parser.error('Issuance requires pre-execution source, actual TRX, coverage, operational certificate and output')
    certificate = qualify(args.root, json.loads(args.source_receipt.read_text()), args.trx,
                          args.coverage_log, args.operational_certificate)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(certificate, indent=2) + '\n')
    print(json.dumps({key: certificate[key] for key in ('Decision', 'ScopedDataBacktestReady', 'FullGlobalReleaseEligible',
                                                       'ExecutionReady', 'RequirementsAccountedFor', 'MandatoryMethodsObserved')}))


if __name__ == '__main__':
    main()
