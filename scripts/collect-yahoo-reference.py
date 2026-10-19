#!/usr/bin/env python3
"""Capture unmodified Yahoo chart responses with explicit yfinance parameters."""
import argparse
from datetime import date, datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
from urllib.parse import parse_qsl, urlencode, urlsplit, urlunsplit


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--configuration', type=Path, default=Path(__file__).resolve().parents[1] / 'docs/certification/LOT2_PROVIDERS.json')
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    import yfinance as yf
    from curl_cffi import requests
    configuration = json.loads(args.configuration.read_text())
    args.output.mkdir(parents=True, exist_ok=True)
    if (args.output / 'collection.json').exists():
        raise ValueError('Retain prior captures; collect into a new directory')
    captures, results = [], []
    parameters = {'auto_adjust': False, 'back_adjust': False, 'repair': False,
                  'rounding': False, 'actions': True, 'keepna': True}

    class CaptureSession(requests.Session):
        def request(self, method, url, *positional, **keywords):
            response = super().request(method, url, *positional, **keywords)
            parts = urlsplit(url)
            if '/v8/finance/chart/' in parts.path:
                symbol, raw = parts.path.split('/')[-1], response.content
                name = f'{symbol}-{len(captures)}.json'
                (args.output / name).write_bytes(raw)
                public = {key: value for key, value in (keywords.get('params') or {}).items() if key not in {'crumb', 'apikey', 'api_key'}}
                clean = urlunsplit((parts.scheme, parts.netloc, parts.path,
                                   urlencode([(key, value) for key, value in parse_qsl(parts.query) if key != 'crumb']), ''))
                captures.append({'Symbol': symbol, 'File': name, 'Url': clean, 'Parameters': public,
                                 'HttpStatus': response.status_code, 'CapturedAtUtc': datetime.now(timezone.utc).isoformat(),
                                 'Sha256': hashlib.sha256(raw).hexdigest()})
            return response

    yf.config.debug.hide_exceptions = False
    start = (date.fromisoformat(configuration['Scope']['From']) - timedelta(days=1)).isoformat()
    # Include later split events through capture time to reverse Yahoo's split-only base.
    end = (datetime.now(timezone.utc).date() + timedelta(days=1)).isoformat()
    with CaptureSession(impersonate='chrome') as session:
        for instrument in configuration['Instruments']:
            symbol = instrument['Symbol']
            try:
                frame = yf.Ticker(symbol, session=session).history(start=start, end=end, interval='1d',
                                                                  timeout=15, **parameters)
                if frame.empty:
                    raise ValueError('Yahoo returned no history')
                frame.to_csv(args.output / (symbol + '.csv'))
                result = {'Symbol': symbol, 'Rows': len(frame), 'First': str(frame.index.min()), 'Last': str(frame.index.max()),
                          'Columns': list(frame.columns)}
            except Exception as error:
                result = {'Symbol': symbol, 'Error': type(error).__name__ + ': ' + str(error)}
            results.append(result)
            (args.output / 'collection.json').write_text(json.dumps({'YFinanceVersion': yf.__version__, 'Parameters': parameters,
                'Captures': captures, 'Results': results}, indent=2) + '\n')
            print(json.dumps(result), flush=True)
    return 2 if any('Error' in result for result in results) else 0


if __name__ == '__main__':
    raise SystemExit(main())
