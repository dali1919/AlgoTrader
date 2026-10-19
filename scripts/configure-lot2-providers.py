#!/usr/bin/env python3
"""Generate scoped acquisition/qualification configuration and optionally probe existing API access."""
import argparse
import json
from pathlib import Path
from certification_providers import configure, load_credentials


def main():
    repository = Path(__file__).resolve().parents[1]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--configuration', type=Path, default=repository / 'docs/certification/LOT2_PROVIDERS.json')
    parser.add_argument('--secrets-file', type=Path, help='Optional external JSON file; environment variables take precedence')
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--probe', action='store_true', help='Four small read-only API requests; consumes existing free-tier quotas')
    args = parser.parse_args()
    values = json.loads(args.secrets_file.read_text(encoding='utf-8')) if args.secrets_file else {}
    configuration = json.loads(args.configuration.read_text(encoding='utf-8'))
    template = json.loads((repository / 'docs/certification/LOT2_QUALIFICATION_PROFILE.template.json').read_text(encoding='utf-8'))
    report = configure(configuration, template, args.output, load_credentials(values), args.probe)
    print(json.dumps(report, indent=2))
    return 1 if args.probe and any(not row['Accepted'] for row in report['Probes']) else 0


if __name__ == '__main__':
    raise SystemExit(main())
