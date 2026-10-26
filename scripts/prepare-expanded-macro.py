"""Convert retained ALFRED captures to native Macro vintages without backdating captures."""
import argparse
import csv
import datetime as dt
import hashlib
import io
import json
import math
from pathlib import Path
from zoneinfo import ZoneInfo


def convert(corpora, destination):
    rows = []
    captures = []
    for corpus in corpora:
        manifest = json.loads((corpus / 'manifest.json').read_text())
        for record in manifest:
            if not record['path'].startswith('macro/'):
                continue
            if record['status'] != 'Captured':
                raise ValueError('Failed vintages cannot silently enter the qualified corpus')
            path = corpus / record['path']; raw = path.read_bytes()
            if hashlib.sha256(raw).hexdigest().lower() != record['sha256'].lower():
                raise ValueError('Source capture checksum mismatch')
            _, series, name = record['path'].split('/')
            vintage = dt.date.fromisoformat(Path(name).stem)
            if series not in ('FEDFUNDS', 'CPIAUCSL', 'UNRATE'):
                raise ValueError('Unsupported monthly macro series')
            available = dt.datetime.combine(vintage + dt.timedelta(days=1), dt.time(), ZoneInfo('America/Chicago')).astimezone(dt.timezone.utc)
            if dt.datetime.fromisoformat(record['observedAt']) < available:
                raise ValueError('Actual source capture cannot precede its vintage availability')
            reader = csv.reader(io.StringIO(raw.decode('utf-8-sig')))
            if next(reader) != ['observation_date', f'{series}_{vintage:%Y%m%d}']:
                raise ValueError('Source did not confirm the exact requested vintage')
            for cells in reader:
                if not cells: continue
                if len(cells) != 2: raise ValueError('A two-column ALFRED CSV is required')
                observation = dt.date.fromisoformat(cells[0])
                if observation > vintage or observation.day != 1:
                    raise ValueError('A macro observation cannot be future-dated or use a different frequency')
                if cells[1] in ('', '.'): continue
                value = float(cells[1])
                if not math.isfinite(value): raise ValueError('Finite source values are required')
                rows.append(dict(VersionId=f'{series}:{vintage}:{observation}', Series=series, ObservationDate=observation.isoformat(),
                                 Value=value, AvailableAtUtc=available.isoformat(), Source=record['sha256'], RecordedAtUtc=record['observedAt']))
            captures.append(record)
    if len({row['VersionId'] for row in rows}) != len(rows):
        raise ValueError('Overlapping source corpora must be reconciled explicitly')
    with destination.open('x') as handle: json.dump(rows, handle)
    with destination.with_suffix('.provenance.json').open('x') as handle:
        json.dump(dict(Captures=captures, Rows=len(rows), KnowledgeMode='HistoricalReconstruction',
                       FirstVintage=min(row['AvailableAtUtc'] for row in rows), LastVintage=max(row['AvailableAtUtc'] for row in rows),
                       Sha256=hashlib.sha256(destination.read_bytes()).hexdigest()), handle, indent=2)
    print(json.dumps(dict(Rows=len(rows), Captures=len(captures), Output=str(destination))), flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(); parser.add_argument('destination', type=Path); parser.add_argument('corpora', nargs='+', type=Path)
    args = parser.parse_args(); convert(args.corpora, args.destination)
