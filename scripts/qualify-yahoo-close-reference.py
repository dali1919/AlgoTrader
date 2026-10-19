#!/usr/bin/env python3
"""Recompute a bounded vendor-EOD qualification from retained Yahoo/native bytes."""
import argparse
import json
from pathlib import Path
from yahoo_close_reference import audit


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--configuration', type=Path, default=Path(__file__).resolve().parents[1] / 'docs/certification/LOT2_PROVIDERS.json')
    parser.add_argument('--campaign', type=Path, required=True)
    parser.add_argument('--yahoo-captures', type=Path, required=True)
    parser.add_argument('--native-database', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    result = audit(json.loads(args.configuration.read_text()), args.campaign, args.yahoo_captures, args.native_database, args.output)
    print(json.dumps({key: value for key, value in result.items() if key != 'Instruments'}, indent=2))
    return 0 if result['PriceReferenceQualified'] else 2


if __name__ == '__main__':
    raise SystemExit(main())
