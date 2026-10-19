#!/usr/bin/env python3
"""Conservative offline evidence retention and SQLite recovery drill.

All paths are relative to an explicitly selected corpus. Protected references must
come from the operator's complete research-reference inventory; this utility does
not infer references or authorize deletion of source versions from application DBs.
"""
import argparse
from contextlib import closing
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import shutil
import sqlite3


def _inside(root, name):
    root = Path(root).resolve()
    path = (root / name).resolve()
    if path == root or not path.is_relative_to(root):
        raise ValueError('Path must identify a file inside the selected corpus')
    return path


def _hash(path):
    digest = hashlib.sha256()
    with Path(path).open('rb') as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            digest.update(chunk)
    return digest.hexdigest()


def protect(root, references):
    result = {}
    for name in references:
        path = _inside(root, name)
        if not path.is_file():
            raise ValueError('Protected reference is absent')
        result[path.relative_to(Path(root).resolve()).as_posix()] = _hash(path)
    return result


def _audit(path, record):
    record = dict(record, utc=datetime.now(timezone.utc).isoformat())
    with Path(path).open('a', encoding='utf-8') as stream:
        stream.write(json.dumps(record, sort_keys=True) + '\n')
        stream.flush()
        os.fsync(stream.fileno())


def snapshot(root, destination, databases, evidence, protection):
    root = Path(root).resolve()
    destination = Path(destination).resolve()
    if destination.exists() or destination.is_relative_to(root):
        raise FileExistsError('Use a new snapshot directory outside the source corpus')
    for name, expected_hash in protection.items():
        if _hash(_inside(root, name)) != expected_hash:
            raise ValueError('Protected source checksum mismatch')
    paths = list(dict.fromkeys(databases + evidence + list(protection)))
    for name in paths:
        if not _inside(root, name).is_file():
            raise ValueError('Snapshot source is absent')
    destination.mkdir(parents=True)
    files = {}
    try:
        for name in paths:
            source = _inside(root, name)
            target = _inside(destination, name)
            target.parent.mkdir(parents=True, exist_ok=True)
            if name in databases:
                # SQLite's backup API includes committed WAL state; ordinary file
                # copying of a live database and its sidecars is deliberately avoided.
                with closing(sqlite3.connect(source.as_uri() + '?mode=ro', uri=True)) as original:
                    with closing(sqlite3.connect(target)) as copied, copied:
                        original.backup(copied)
                        _check_database(copied)
            else:
                shutil.copy2(source, target)
            files[name] = {'sha256': _hash(target), 'database': name in databases}
        for name, expected_hash in protection.items():
            if _hash(_inside(root, name)) != expected_hash:
                raise ValueError('Protected source changed during snapshot')
        (destination / 'snapshot.json').write_text(json.dumps({
            'schema': 1, 'createdUtc': datetime.now(timezone.utc).isoformat(),
            'files': files, 'protectedReferences': protection,
            'scope': 'Explicit corpus only; cross-database consistency requires quiesced writers.'
        }, indent=2), encoding='utf-8')
    except Exception:
        shutil.rmtree(destination)
        raise


def _check_database(connection):
    if connection.execute('PRAGMA integrity_check').fetchall() != [('ok',)]:
        raise ValueError('SQLite physical integrity failed')
    if connection.execute('PRAGMA foreign_key_check').fetchall():
        raise ValueError('SQLite foreign-key integrity failed')


def retain(root, candidates, protection, audit):
    root = Path(root).resolve()
    for name, expected_hash in protection.items():
        if _hash(_inside(root, name)) != expected_hash:
            raise ValueError('Protected reference changed; stop retention and investigate')
    protection = {_inside(root, name).relative_to(root).as_posix(): value for name, value in protection.items()}
    paths = []
    seen = set()
    for name in candidates:
        path = _inside(root, name)
        relative = path.relative_to(root).as_posix()
        if relative in protection or not path.is_file():
            raise ValueError('Refusing referenced or absent retention candidate')
        # Operational stores and journals are never retention candidates here.
        if path.suffix.lower() in {'.db', '.sqlite', '.sqlite3'} or path.name.endswith(('-wal', '-shm', '-journal')):
            raise ValueError('Refusing database or recovery sidecar deletion')
        if relative not in seen:
            paths.append((relative, path, _hash(path)))
            seen.add(relative)
    _audit(audit, {'operation': 'retention', 'status': 'planned',
                   'candidates': [{'path': name, 'sha256': digest} for name, _, digest in paths]})
    deleted = []
    for name, path, digest in paths:
        if _hash(path) != digest:
            raise ValueError('Retention candidate changed after planning')
        path.unlink()
        deleted.append(name)
    _audit(audit, {'operation': 'retention', 'status': 'complete', 'deleted': deleted})


def restore(snapshot_directory, destination, audit):
    source = Path(snapshot_directory).resolve()
    target = Path(destination).resolve()
    if target.exists() or target.is_relative_to(source):
        raise FileExistsError('Restore requires a new directory outside the snapshot')
    entries = list(source.rglob('*'))
    if any(path.is_symlink() for path in entries):
        raise ValueError('Snapshot symbolic links are not trusted')
    manifest = json.loads((source / 'snapshot.json').read_text(encoding='utf-8'))
    declared = set(manifest['files']) | {'snapshot.json'}
    actual = {path.relative_to(source).as_posix() for path in entries if path.is_file()}
    if actual != declared:
        raise ValueError('Snapshot contains undeclared or missing files')
    for name, metadata in manifest['files'].items():
        path = _inside(source, name)
        if _hash(path) != metadata['sha256']:
            raise ValueError('Snapshot checksum mismatch')
        if metadata['database']:
            with closing(sqlite3.connect(path.as_uri() + '?mode=ro', uri=True)) as connection:
                _check_database(connection)
    target.mkdir(parents=True)
    try:
        for name, metadata in manifest['files'].items():
            copied = _inside(target, name)
            copied.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(_inside(source, name), copied)
            if _hash(copied) != metadata['sha256']:
                raise ValueError('Restored checksum mismatch')
            if metadata['database']:
                with closing(sqlite3.connect(copied.as_uri() + '?mode=ro', uri=True)) as connection:
                    _check_database(connection)
        shutil.copy2(source / 'snapshot.json', target / 'snapshot.json')
        _audit(audit, {'operation': 'restore', 'status': 'complete',
                       'snapshotManifestSha256': _hash(source / 'snapshot.json'),
                       'restoredFiles': sorted(manifest['files'])})
    except Exception:
        shutil.rmtree(target)
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('operation', choices=['snapshot', 'retain', 'restore'])
    parser.add_argument('--root', required=True)
    parser.add_argument('--destination')
    parser.add_argument('--database', action='append', default=[])
    parser.add_argument('--evidence', action='append', default=[])
    parser.add_argument('--references', help='JSON object mapping protected relative paths to SHA256')
    parser.add_argument('--candidate', action='append', default=[])
    parser.add_argument('--audit')
    args = parser.parse_args()
    references = json.loads(Path(args.references).read_text()) if args.references else {}
    if args.operation == 'snapshot':
        if not args.destination:
            parser.error('snapshot requires --destination')
        snapshot(args.root, args.destination, args.database, args.evidence, references)
    elif args.operation == 'retain':
        if not args.references or not args.audit:
            parser.error('retain requires --references and --audit')
        retain(args.root, args.candidate, references, args.audit)
    else:
        if not args.destination or not args.audit:
            parser.error('restore requires --destination and --audit')
        restore(args.root, args.destination, args.audit)


if __name__ == '__main__':
    main()

