# Portable retention and recovery drill

This procedure covers an explicitly inventoried test corpus. It does not replace a complete production reference graph, Windows/deployment qualification or operator sign-off.

1. Quiesce writers across stores. Review the complete research-reference inventory and retain a trusted JSON mapping of protected relative paths to SHA-256 as protected.json outside the corpus. The utility cannot infer missing references. Database paths must be declared with --database; do not copy live SQLite files as ordinary files or discard recovery sidecars.
2. Snapshot with SQLite's online backup API into a new directory outside the corpus:
```bash
python3 scripts/evidence-retention-recovery.py snapshot --root /tmp/lot4-corpus --destination /tmp/lot4-snapshot --database risk.db --evidence referenced.json --references /tmp/protected.json
```
3. Review explicit orphan candidates, then retain away only named unreferenced non-database files:
```bash
python3 scripts/evidence-retention-recovery.py retain --root /tmp/lot4-corpus --references /tmp/protected.json --candidate orphan.txt --audit /tmp/lot4-audit.jsonl
```
Protected hashes are checked; referenced files, aliases, path escapes, databases and recovery sidecars are refused. A flushed planned record precedes deletion; completion is recorded afterward. An interrupted planned record requires investigation rather than a success claim. In-database source-version retention is unsupported.
4. Retain the approved snapshot-manifest hash separately. Restore into a new directory:
```bash
python3 scripts/evidence-retention-recovery.py restore --root /tmp/lot4-snapshot --destination /tmp/lot4-restored --audit /tmp/lot4-audit.jsonl
```
The utility rejects symlinks, unexpected/missing files and checksum changes, verifies SQLite physical/foreign-key integrity, copies only declared files, verifies copies, and refuses overwrite. A trusted manifest is required; rewriting both the snapshot and trusted manifest is outside this drill's authenticity guarantee.
5. Reopen the actual application in isolation and reproduce every dependent research snapshot before any operator-led cutover. The portable generic corpus drill does not prove this deployed step.
```bash
python3 -m unittest discover -s scripts/tests -p test_evidence_retention_recovery.py -v
```
Five executed tests cover reference preservation and accountable deletion/recovery, tampering/overwrite refusal, undeclared files/symlinks, stale protected sources, and canonicalized reference aliases.

