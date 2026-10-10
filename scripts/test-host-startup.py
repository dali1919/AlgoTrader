"""Offline startup regression, including an existing auxiliary-only database."""
import json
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
               ASPNETCORE_URLS='http://127.0.0.1:5187')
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
                    except (OSError, urllib.error.URLError):
                        time.sleep(.2)
                else:
                    log.seek(0)
                    raise RuntimeError('Readiness timeout: ' + log.read())
                assert readiness['status'] == 'Healthy'
                assert {'budget', 'trading-database'} <= set(readiness['checks'])
                with urllib.request.urlopen('http://127.0.0.1:5187/api/version', timeout=2) as response:
                    version = json.loads(response.read())
                assert version['version'] != 'unknown'
                assert version['framework'].startswith('.NET')
                with urllib.request.urlopen('http://127.0.0.1:5187/api/telemetry/research', timeout=2) as response:
                    telemetry = json.loads(response.read())
                assert telemetry['runs'] == 0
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
