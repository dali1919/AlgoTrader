"""Offline startup regression, including an existing auxiliary-only database."""
import json
from urllib.error import HTTPError, URLError
import os
import pathlib
import sqlite3
import subprocess
import tempfile
import time
import urllib.request

root = pathlib.Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory() as folder:
    db = pathlib.Path(folder) / 'algtrader-industrial.db'
    with sqlite3.connect(db) as conn:
        conn.execute('CREATE TABLE previous_auxiliary_table(id TEXT PRIMARY KEY)')
        conn.execute("INSERT INTO previous_auxiliary_table VALUES('preserve-me')")
    env = dict(os.environ, Research__DatabasePath=str(pathlib.Path(folder) / 'research.db'),
               Research__Enabled='false', DataHub__Enabled='false', ASPNETCORE_ENVIRONMENT='Development',
               ASPNETCORE_URLS='http://127.0.0.1:5187',
               ALGOTRADER_ADMIN_TOKEN='test-only-admin-token')
    for attempt in range(2):
        with tempfile.TemporaryFile(mode='w+') as log:
            process = subprocess.Popen(['dotnet', str(root / 'src/AlgoTrader.Host/bin/Release/net8.0/AlgoTrader.Host.dll')], env=env, stdout=log, stderr=log)
            try:
                for _ in range(100):
                    if process.poll() is not None:
                        log.seek(0)
                        raise RuntimeError(log.read())
                    try:
                        with urllib.request.urlopen('http://127.0.0.1:5187/health/ready', timeout=1) as response:
                            readiness = json.loads(response.read())
                            if response.status == 200:
                                break
                    except (OSError, URLError):
                        time.sleep(.2)
                else:
                    log.seek(0)
                    raise RuntimeError('Readiness timeout: ' + log.read())
                assert readiness['status'] == 'Healthy'
                assert {'budget', 'trading-database'} <= set(readiness['checks'])
                try:
                    urllib.request.urlopen('http://127.0.0.1:5187/api/version', timeout=2)
                    raise AssertionError('API route accepted a request without the admin token')
                except HTTPError as error:
                    assert error.code == 401

                def authenticated_get(path):
                    request = urllib.request.Request(
                        'http://127.0.0.1:5187' + path,
                        headers={'X-Admin-Token': env['ALGOTRADER_ADMIN_TOKEN']})
                    return urllib.request.urlopen(request, timeout=2)

                with authenticated_get('/api/version') as response:
                    version = json.loads(response.read())
                assert version['version'] != 'unknown'
                assert version['framework'].startswith('.NET')
                with authenticated_get('/api/telemetry/research') as response:
                    telemetry = json.loads(response.read())
                assert telemetry['runs'] == 0
                with authenticated_get('/api/strategies') as response:
                    strategies = json.loads(response.read())
                assert isinstance(strategies, list)
                with authenticated_get('/api/market/bars/SPX?from=2020-01-01T00%3A00%3A00Z&to=2020-01-03T00%3A00%3A00Z') as response:
                    assert response.status == 200
                with urllib.request.urlopen('http://127.0.0.1:5187/swagger/v1/swagger.json', timeout=5) as response:
                    openapi = json.loads(response.read())
                assert openapi['openapi'].startswith('3.')
                assert '/api/quant/black-scholes' in openapi['paths']
                with sqlite3.connect(db) as conn:
                    assert conn.execute('SELECT id FROM previous_auxiliary_table').fetchone()[0] == 'preserve-me'
            finally:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
print('PASS: actual host startup and restart with auxiliary-only SQLite, no external data/API calls')
