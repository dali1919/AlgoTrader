#!/usr/bin/env python3
"""Issue only the explicitly limited current-vintage reference-deployment certificate."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
from lot2_reference_deployment import verify_financials
from lot2_scoped_certificate import assess_receipts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--directory', type=Path, required=True)
    args = parser.parse_args()
    repository = Path(__file__).resolve().parents[1]
    directory = args.directory.resolve()
    if not directory.is_relative_to(repository / 'TestResults/ReferenceDeployment'):
        raise ValueError('Evidence must belong to an isolated reference deployment')
    contract_path = repository / 'docs/certification/LOT2_REFERENCE_CERTIFICATION.json'
    contract = json.loads(contract_path.read_text())
    financial = verify_financials(repository, directory)
    native = json.loads((directory / 'native-reopen.json').read_text())
    recovery = json.loads((directory / 'recovery.json').read_text())
    result = assess_receipts(contract, native, recovery, financial, actual_windows=os.name == 'nt')
    result.update(CertificateId=contract['CertificateId'], Scope=contract['Scope'], Exclusions=contract['ExplicitExclusions'],
                  IssuedAtUtc=datetime.now(timezone.utc).isoformat(), ContractSha256=hashlib.sha256(contract_path.read_bytes()).hexdigest(),
                  ExecutionCommit=os.environ.get('GITHUB_SHA'), EvidenceRetentionDays=90,
                  EvidenceHashes={name: hashlib.sha256((directory / name).read_bytes()).hexdigest()
                                  for name in ('native-reopen.json', 'recovery.json', 'financial-oracle.json', 'production-returns.json', 'native-before.json')})
    (directory / 'certificate.json').write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps(result, indent=2))
    return 0 if result['ScopedReleaseEligible'] else 2


if __name__ == '__main__':
    raise SystemExit(main())
