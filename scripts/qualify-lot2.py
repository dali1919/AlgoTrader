#!/usr/bin/env python3
"""Verify the ten remaining Lot 2 requirements against a reviewed evidence package."""
import argparse
import json
from pathlib import Path
import sys
from lot2_qualification import REQUIREMENTS, package_hash, scope_hash, qualify
from lot2_preflight import preflight


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("profile", type=Path)
    parser.add_argument("--root", type=Path, help="Evidence root; defaults to profile directory")
    parser.add_argument("--output", type=Path, help="Write a machine-readable result, including input errors")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--preflight", action="store_true", help="Inspect every evidence gap before review; never authorizes release")
    mode.add_argument("--review-digests", action="store_true", help="Print digests to bind an actual review; does not approve anything")
    args = parser.parse_args()
    try:
        if args.profile.stat().st_size > 4 * 1024 * 1024:
            raise ValueError("Qualification profile exceeds 4 MiB")
        profile = json.loads(args.profile.read_text())
        if args.preflight:
            result = preflight(profile, args.root or args.profile.parent)
            status = 2
        elif args.review_digests:
            result = {"ScopeSha256": scope_hash(profile["Scope"]), "PackageSha256": package_hash(profile),
                      "Note": "These values identify the reviewed inputs; no approval is granted by this command"}
            status = 0
        else:
            result = qualify(profile, args.root or args.profile.parent)
            status = 0 if result["ReleaseEligible"] else 2
    except (ValueError, KeyError, TypeError, OSError) as error:
        result = {"ReleaseEligible": False, "Blockers": REQUIREMENTS, "InputError": str(error)}
        status = 1
    body = json.dumps(result, indent=2) + "\n"
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(body)
    print(body, end="")
    return status


if __name__ == "__main__":
    sys.exit(main())
