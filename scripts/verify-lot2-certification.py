#!/usr/bin/env python3
"""Generate or verify the retained, scoped Lot 2 integrity report."""
import argparse
import json
from pathlib import Path
import sys
from lot2_certification import build_report, render_report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Reject stale reports without changing files")
    args = parser.parse_args()
    repository = Path(__file__).resolve().parents[1]
    try:
        report = build_report(repository)
        artifacts = {"docs/certification/LOT2_INTEGRITY.json": json.dumps(report, indent=2, ensure_ascii=False) + "\n",
                     "docs/certification/LOT2_INTEGRITY.md": render_report(report)}
        for relative, expected in artifacts.items():
            path = repository / relative
            if args.check:
                if not path.is_file() or path.read_bytes() != expected.encode("utf-8"):
                    raise ValueError("Stale or altered report: " + relative)
            else:
                path.write_bytes(expected.encode("utf-8"))
    except (ValueError, KeyError, OSError) as error:
        print(str(error), file=sys.stderr)
        return 1
    print(f"Lot 2: {report['RequirementCount']} requirements; {report['ExecutedTestCases']} passing cases; "
          f"{len(report['P0Blockers'])} P0 blockers; verdict {report['Verdict']}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
