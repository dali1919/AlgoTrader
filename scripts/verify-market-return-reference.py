#!/usr/bin/env python3
"""Verify a bounded, separately sourced price/action reference JSON document."""
import argparse
import json
from pathlib import Path
import sys
from market_return_reference import verify_return_reference


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    args = parser.parse_args()
    try:
        if args.reference.stat().st_size > 16 * 1024 * 1024:
            raise ValueError("Reference document exceeds 16 MiB")
        report = verify_return_reference(json.loads(args.reference.read_text()))
        print(json.dumps(report, indent=2))
        return 0 if report["Accepted"] else 2
    except (ValueError, OSError) as error:
        print("Reference rejected: " + str(error), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
