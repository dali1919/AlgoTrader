#!/usr/bin/env python3
"""Replay an explicitly reviewed, hash-bound manifest without fitting models."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import re
import subprocess


def replay_verified(job, root, dotnet, runner):
    policy = Path(job['policy']).resolve()
    expected = job['sha256']
    if hashlib.sha256(policy.read_bytes()).hexdigest().lower() != expected.lower():
        return {'id': job['id'], 'symbols': job['symbols'], 'status': 'BlockedPolicyHashMismatch'}
    destination = root / job['id']
    result = subprocess.run([dotnet, runner, str(policy), expected, str(destination)], capture_output=True, text=True, timeout=600)
    (root / (job['id'] + '.log')).write_text(result.stdout + result.stderr)
    if result.returncode:
        return {'id': job['id'], 'symbols': job['symbols'], 'status': 'BlockedNativeAdmission',
                'exitCode': result.returncode, 'reason': (result.stderr or result.stdout)[-1500:]}
    admission_path = destination / 'admission.json'
    admission = json.loads(admission_path.read_text())
    source_profile = json.loads(policy.read_text()).get('FundamentalProfile', 'Corporate-Compact-v2')
    required_files = {f'{kind}-{horizon}.jsonl' for kind in ['training', 'inference'] for horizon in [63, 252]}
    if (admission.get('PolicySha256', '').lower() != expected.lower()
            or source_profile not in ['Corporate-Compact-v2', 'Corporate-NonDebt-P8-v1']
            or admission.get('FundamentalProfile') != source_profile
            or set(admission.get('Files', {})) != required_files
            or not admission.get('Inventory')
            or {row['Symbol'] for row in admission['Inventory']} != set(job['symbols'])):
        raise ValueError('Native admission must bind the reviewed policy, profile, issuer inventory and all four exports')
    for name, expected_hash in admission['Files'].items():
        if hashlib.sha256((destination / name).read_bytes()).hexdigest().lower() != expected_hash.lower():
            raise ValueError('Native export hash mismatch')
    return {'id': job['id'], 'symbols': job['symbols'], 'status': 'NativeAdmissionVerified',
            'policySha256': expected, 'profile': admission['FundamentalProfile'], 'inventory': admission['Inventory'],
            'admissionSha256': hashlib.sha256(admission_path.read_bytes()).hexdigest()}


def replay(job, root, dotnet, runner):
    try:
        return replay_verified(job, root, dotnet, runner)
    except (OSError, ValueError, KeyError, subprocess.TimeoutExpired) as error:
        return {'id': job['id'], 'symbols': job.get('symbols', []), 'status': 'BlockedReplayExecution',
                'reason': type(error).__name__ + ': ' + str(error)[:1000]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('manifest')
    parser.add_argument('new_output')
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--runner', required=True)
    parser.add_argument('--workers', type=int, choices=[1, 2], default=1)
    args = parser.parse_args()
    jobs = json.loads(Path(args.manifest).read_text())
    if (not jobs or len({j['id'] for j in jobs}) != len(jobs)
            or any(not re.fullmatch(r'[A-Za-z0-9_.-]+', j['id']) or j['id'] in ['.', '..'] for j in jobs)):
        raise ValueError('Unique filesystem-safe reviewed job identifiers are required')
    root = Path(args.new_output).resolve()
    root.mkdir(parents=True, exist_ok=False)
    results = []
    with ThreadPoolExecutor(max_workers=args.workers) as pool:
        for result in pool.map(lambda j: replay(j, root, args.dotnet, str(Path(args.runner).resolve())), jobs):
            results.append(result)
            (root / 'dispositions.json').write_text(json.dumps(results, indent=2) + '\n')
            print(result['id'], result['status'], flush=True)
    summary = {'jobs': len(jobs), 'passed': sum(r['status'] == 'NativeAdmissionVerified' for r in results),
               'blocked': sum(r['status'] != 'NativeAdmissionVerified' for r in results), 'modelFits': 0,
               'dispositionsSha256': hashlib.sha256((root / 'dispositions.json').read_bytes()).hexdigest()}
    (root / 'completion.json').write_text(json.dumps(summary, indent=2) + '\n')
    return 0 if summary['blocked'] == 0 else 1


if __name__ == '__main__':
    raise SystemExit(main())
