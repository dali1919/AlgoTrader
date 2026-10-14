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
    log_directory = pathlib.Path(folder) / 'logs'
    env = dict(os.environ, Logging__LogDirectory=str(log_directory), Research__DatabasePath=str(pathlib.Path(folder) / 'research.db'),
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

                with authenticated_get('/api/agents/modules') as response:
                    modules = json.loads(response.read())
                assert len(modules) == 5
                assert all(not module['enabled'] for module in modules)
                assert next(module for module in modules if module['name'] == 'Aggregation')['payloadSchema'] == 'Aggregation/2'
                with authenticated_get('/api/agents/aggregation/configuration') as response:
                    policy = json.loads(response.read())
                assert policy['algorithmVersion'] == 'amplitude-change-trend-v1'
                assert len(policy['configurationHash']) == 64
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
                for source_path in [
                    '/api/sources/macro/GDP',
                    '/api/sources/market/SPY?fromUtc=2025-01-01T00%3A00%3A00Z',
                    '/api/sources/news/events',
                    '/api/sources/equity/sec%3A0000320193',
                ]:
                    with authenticated_get(source_path) as response:
                        assert response.status == 200
                        assert json.loads(response.read()) == []
                source_request = urllib.request.Request(
                    'http://127.0.0.1:5187/api/sources/equity/sec/import/0000320193',
                    method='POST', data=b'',
                    headers={'X-Admin-Token': env['ALGOTRADER_ADMIN_TOKEN']})
                try:
                    urllib.request.urlopen(source_request, timeout=2)
                    raise AssertionError('Unconfigured SEC collection was accepted')
                except HTTPError as error:
                    assert error.code == 400
                with authenticated_get('/api/market/bars/SPX?from=2020-01-01T00%3A00%3A00Z&to=2020-01-03T00%3A00%3A00Z') as response:
                    assert response.status == 200
                with urllib.request.urlopen('http://127.0.0.1:5187/swagger/v1/swagger.json', timeout=5) as response:
                    openapi = json.loads(response.read())
                assert openapi['openapi'].startswith('3.')
                assert '/api/quant/black-scholes' in openapi['paths']
                assert '/api/sources/snapshots' in openapi['paths']
                assert '/api/document-versions/{id}/manifest' in openapi['paths']
                with sqlite3.connect(db) as conn:
                    assert conn.execute('SELECT id FROM previous_auxiliary_table').fetchone()[0] == 'preserve-me'
            finally:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
    log_files = list(log_directory.glob('algotrader-*.log'))
    assert log_files, 'Expected the host to create a rolling text log file'
    assert len(log_files) <= 30, 'Release log retention exceeded its configured file limit'
    assert sum(path.stat().st_size for path in log_files) <= 30 * 10 * 1024 * 1024, 'Release log retention exceeded its configured size limit'
    assert any('[INF]' in path.read_text(encoding='utf-8') for path in log_files), 'Expected readable Information-level file logs'

    debug_log_directory = pathlib.Path(folder) / 'debug-logs'
    debug_env = dict(
        env,
        Logging__LogDirectory=str(debug_log_directory),
        Research__DatabasePath=str(pathlib.Path(folder) / 'debug-research.db'),
        ASPNETCORE_URLS='http://127.0.0.1:5188')
    with tempfile.TemporaryFile(mode='w+') as debug_output:
        debug_process = subprocess.Popen(
            ['dotnet', str(root / 'src/AlgoTrader.Host/bin/Debug/net8.0/AlgoTrader.Host.dll')],
            env=debug_env,
            stdout=debug_output,
            stderr=debug_output)
        try:
            for _ in range(100):
                if debug_process.poll() is not None:
                    debug_output.seek(0)
                    raise RuntimeError(debug_output.read())
                try:
                    with urllib.request.urlopen('http://127.0.0.1:5188/health/ready', timeout=1) as response:
                        assert json.loads(response.read())['status'] == 'Healthy'
                        break
                except (OSError, URLError):
                    time.sleep(.2)
            else:
                debug_output.seek(0)
                raise RuntimeError('Debug startup timeout: ' + debug_output.read())
        finally:
            debug_process.terminate()
            try:
                debug_process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                debug_process.kill()
                debug_process.wait()

    debug_log_files = list(debug_log_directory.glob('algotrader-*.log'))
    assert debug_log_files, 'Expected the Debug host to create a rolling text log file'
    assert len(debug_log_files) <= 7, 'Debug log retention exceeded its configured file limit'
    assert sum(path.stat().st_size for path in debug_log_files) <= 7 * 10 * 1024 * 1024, 'Debug log retention exceeded its configured size limit'
    debug_log_text = '\n'.join(path.read_text(encoding='utf-8') for path in debug_log_files)
    assert '[DBG]' in debug_log_text, 'Expected Debug builds to include Debug-level log events'
    assert 'Debug build logging profile is active.' in debug_log_text

print('PASS: Debug/Release log levels, startup, restart, and bounded rolling text logs')
