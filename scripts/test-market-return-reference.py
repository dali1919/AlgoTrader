#!/usr/bin/env python3
"""Retain executable synthetic financial-oracle qualification and source bindings."""
import hashlib
import importlib.util
import json
from pathlib import Path
import sys
import unittest


def main():
    repository = Path(__file__).resolve().parents[1]
    sources = ["scripts/market_return_reference.py", "scripts/verify-market-return-reference.py",
               "scripts/tests/test_market_return_reference.py", "scripts/test-market-return-reference.py"]
    spec = importlib.util.spec_from_file_location("return_reference_tests", repository / sources[2])
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromModule(module))
    output = repository / "TestResults/FinancialReference/oracle.json"
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps({"Scope": "Synthetic independent arithmetic and source-vintage contract only",
                                 "Accepted": result.wasSuccessful(), "Executed": result.testsRun,
                                 "SourceHashes": {path: hashlib.sha256((repository / path).read_bytes()).hexdigest() for path in sources}}, indent=2) + "\n")
    return 0 if result.wasSuccessful() else 1


if __name__ == "__main__":
    sys.exit(main())
