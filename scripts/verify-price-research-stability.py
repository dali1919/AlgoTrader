#!/usr/bin/env python3
"""Fail closed on drift of the qualified price reference and its market-only comparator."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path

POLICY = "docs/certification/PRICE_RESEARCH_STABILITY.json"
CORPUS = "docs/certification/evidence/lot2/scoped-reference-deployment/corpus/"
MANIFEST = CORPUS + "manifest.json"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify(root, output=None):
    root = Path(root)
    policy = json.loads((root / POLICY).read_text())
    for path, expected in policy["PreservedFilesSha256"].items():
        if digest(root / path) != expected:
            raise ValueError(f"Frozen reference changed: {path}")
    manifest = json.loads((root / MANIFEST).read_text())
    if manifest["CompressedSha256"] != policy["PreservedFilesSha256"][CORPUS + "retained-corpus.json.gz"]:
        raise ValueError("Manifest compressed anchor differs from the approved reference")
    if manifest["UncompressedSha256"] != policy["DecodedCorpusSha256"]:
        raise ValueError("Manifest decoded anchor differs from the approved reference")
    with gzip.open(root / CORPUS / "retained-corpus.json.gz", "rb") as stream:
        decoded = stream.read(100_000_001)
    if len(decoded) > 100_000_000 or hashlib.sha256(decoded).hexdigest() != policy["DecodedCorpusSha256"]:
        raise ValueError("Decoded corpus changed")
    certificate = json.loads((root / "docs/certification/LOT2_REFERENCE_CERTIFICATION.json").read_text())
    if certificate["Scope"] != policy["Scope"]:
        raise ValueError("Certificate scope differs from the maintenance policy")
    result = {
        "PolicyId": policy["PolicyId"],
        "PolicySha256": digest(root / POLICY),
        "Decision": "FrozenPriceReferenceUnchanged",
        "Scope": policy["Scope"],
        "VerifiedFilesSha256": policy["PreservedFilesSha256"],
        "ComparisonProtocolVerified": False,
    }
    if output is not None:
        path = Path(output) / "protocol.json"
        if json.loads(path.read_text()) != policy["ComparisonProtocol"]:
            raise ValueError("Market-only comparison protocol changed; use a separately versioned experiment")
        result["ComparisonProtocolVerified"] = True
        result["ProtocolSha256"] = digest(path)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--output", type=Path, help="Verify an executed campaign and retain its stability receipt")
    args = parser.parse_args()
    result = verify(args.root, args.output)
    if args.output is not None:
        (args.output / "price-stability.json").write_text(json.dumps(result, indent=2) + "\n")
    print(json.dumps(result))


if __name__ == "__main__":
    main()
