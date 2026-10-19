"""Plan certification acquisition independently of production convenience fallbacks."""
from datetime import date, datetime, timedelta, timezone
import hashlib
import json
import os
import math
from pathlib import Path
import urllib.error
import urllib.parse
import urllib.request


CREDENTIALS = {'TwelveData': ['TWELVEDATA_API_KEY'], 'Alpaca': ['ALPACA_API_KEY_ID', 'ALPACA_API_SECRET_KEY'],
               'AlphaVantage': ['ALPHAVANTAGE_API_KEY'], 'FRED': ['FRED_API_KEY']}


def load_credentials(values=None, environment=None):
    values, environment = values or {}, os.environ if environment is None else environment
    return {name: environment.get(name) or values.get(name, '') for names in CREDENTIALS.values() for name in names}


def build_plan(configuration):
    scope = configuration['Scope']
    start, end = date.fromisoformat(scope['From']), date.fromisoformat(scope['To'])
    instruments = configuration['Instruments']
    if not start <= end <= datetime.now(timezone.utc).date() or len(instruments) != 10 or len({x['InstrumentId'] for x in instruments}) != 10:
        raise ValueError('Require exact ten-instrument inventory and bounded historical dates')
    if configuration.get('AllowProxySubstitution') is not False or configuration.get('IndependentDailyPairRequired') is not True:
        raise ValueError('Certification requires direct instruments and independent daily comparison')
    if configuration['DailyPricePriority'] != ['TwelveData', 'Alpaca']:
        raise ValueError('Daily policy must exclude weekly-only and macro sources')
    policies = configuration['Providers']
    if (policies['Alpaca']['Feed'] != 'sip' or policies['Alpaca']['Adjustment'] != 'raw'
            or policies['Alpaca']['AllowIexFallback'] is not False
            or policies['TwelveData']['Adjustment'] != 'none'
            or policies['AlphaVantage']['DailySubstitutionAllowed'] is not False):
        raise ValueError('Certification requires raw daily comparisons, SIP and no weekly substitution')
    reconciliation = configuration.get('ReconciliationPolicy', {'AbsoluteTolerance':0.01,'RelativeTolerance':0.0001,'CompareAdjustedClose':False,'MinimumProviderCount':2})
    if (reconciliation.get('MinimumProviderCount') != 2
            or any(not isinstance(reconciliation.get(key),(int,float)) or not math.isfinite(reconciliation[key]) or reconciliation[key]<0 for key in ('AbsoluteTolerance','RelativeTolerance'))):
        raise ValueError('Certification requires finite tolerances and two independent providers')
    requests, unresolved = [], []
    for instrument in instruments:
        if instrument.get('UnresolvedReason'):
            unresolved.append({'InstrumentId': instrument['InstrumentId'], 'Reason': instrument['UnresolvedReason']})
        if len(instrument['Providers']) == 2:
            common_start = max(date.fromisoformat(policies[name].get('EarliestRequestDate', start.isoformat()))
                               for name in instrument['Providers'])
            if start < common_start:
                unresolved.append({'InstrumentId': instrument['InstrumentId'], 'From': start.isoformat(),
                                   'To': min(end, common_start - timedelta(days=1)).isoformat(),
                                   'Reason': 'Second independent daily source required before common provider coverage; subject to sourced instrument lifetime'})
        for provider in instrument['Providers']:
            if provider not in configuration['DailyPricePriority']:
                raise ValueError('Unsupported daily provider')
            policy = configuration['Providers'][provider]
            first = max(start, date.fromisoformat(policy.get('EarliestRequestDate', start.isoformat())))
            for year in range(first.year, end.year + 1):
                lower, upper = max(first, date(year, 1, 1)), min(end, date(year, 12, 31))
                parameters = {'adjust': 'none', 'interval': '1day', 'outputsize': 5000} if provider == 'TwelveData' else {
                    'feed': 'sip', 'adjustment': 'raw', 'timeframe': '1Day', 'limit': 10000}
                requests.append({'Provider': provider, 'InstrumentId': instrument['InstrumentId'], 'Symbol': instrument['Symbol'],
                                 'From': lower.isoformat(), 'To': upper.isoformat(), 'Convention': 'Raw', 'Parameters': parameters})
    return {'Scope': {**scope, 'Instruments': [x['InstrumentId'] for x in instruments],
                      'Calendars': sorted({x['Calendar'] for x in instruments}),
                      'InstrumentCalendars': {x['InstrumentId']: x['Calendar'] for x in instruments}},
            'Instruments': instruments, 'DailyPricePriority': configuration['DailyPricePriority'], 'Requests': requests,
            'Unresolved': unresolved, 'RequiresCompletePagination': True, 'RequiresIndependentDailyPair': True,
            'Recovery': configuration['Recovery'], 'ReconciliationPolicy': reconciliation, 'CalendarReferences': configuration.get('CalendarReferences', []), 'ScopeLimits': configuration.get('ScopeLimits', []), 'ReleaseEligible': False,
            'Status': 'AcquisitionPlanOnly; access probes do not qualify full historical coverage or factor vintages'}


def http_get(endpoint, parameters, headers):
    query = urllib.parse.urlencode(parameters)
    separator = '&' if '?' in endpoint else '?'
    url = endpoint + separator + query if query else endpoint
    request = urllib.request.Request(url,
                                     headers={'User-Agent': 'AlgoTrader-DataCertification/1.0', **headers})
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            return response.status, response.read(4 * 1024 * 1024)
    except urllib.error.HTTPError as error:
        return error.code, error.read(128 * 1024)


def probe_provider(provider, credentials, transport=http_get):
    row = {'Provider': provider, 'CapturedAtUtc': datetime.now(timezone.utc).isoformat(), 'ReleaseEligible': False}
    if any(not credentials.get(name) for name in CREDENTIALS[provider]):
        return {**row, 'Accepted': False, 'Status': 'MissingCredentials'}
    headers = {}
    if provider == 'Alpaca':
        endpoint = 'https://data.alpaca.markets/v2/stocks/bars'
        params = {'symbols': 'AAPL', 'timeframe': '1Day', 'start': '2016-01-04T00:00:00Z', 'end': '2016-01-08T00:00:00Z', 'limit': 3, 'adjustment': 'raw', 'feed': 'sip'}
        headers = {'APCA-API-KEY-ID': credentials['ALPACA_API_KEY_ID'], 'APCA-API-SECRET-KEY': credentials['ALPACA_API_SECRET_KEY']}
    elif provider == 'TwelveData':
        endpoint = 'https://api.twelvedata.com/time_series'
        params = {'symbol': 'AAPL', 'interval': '1day', 'start_date': '2024-01-02', 'end_date': '2024-01-05', 'outputsize': 3, 'adjust': 'none', 'apikey': credentials['TWELVEDATA_API_KEY']}
    elif provider == 'AlphaVantage':
        endpoint = 'https://www.alphavantage.co/query'
        params = {'function': 'TIME_SERIES_WEEKLY_ADJUSTED', 'symbol': 'AAPL', 'apikey': credentials['ALPHAVANTAGE_API_KEY']}
    else:
        endpoint = 'https://api.stlouisfed.org/fred/series/observations'
        params = {'series_id': 'CPIAUCSL', 'file_type': 'json', 'limit': 1, 'api_key': credentials['FRED_API_KEY']}
    try:
        status, content = transport(endpoint, params, headers)
        digest = hashlib.sha256(content).hexdigest()
        data = json.loads(content)
        if not isinstance(data, dict):
            raise ValueError('Expected provider object')
        values = data.get('values') or data.get('observations') or data.get('Weekly Adjusted Time Series')
        if provider == 'Alpaca': values = any(data.get('bars', {}).values())
        accepted = status == 200 and bool(values) and not any(k in data for k in ('error', 'error_message', 'Information', 'Note')) and data.get('status') != 'error'
        message = data.get('message') or data.get('error_message') or data.get('Information') or data.get('Note')
        if isinstance(message, str):
            for value in credentials.values():
                if value: message = message.replace(value, '[REDACTED]')
        return {**row, 'Endpoint': endpoint, 'HttpStatus': status, 'ProviderCode': data.get('code'),
                'Accepted': accepted, 'Status': 'AccessibleProbeOnly' if accepted else 'Rejected',
                'Message': message, 'RawResponseSha256': digest}
    except (OSError, ValueError, TypeError) as error:
        # Exception strings can contain credential-bearing URLs. Retain only their type.
        return {**row, 'Accepted': False, 'Status': 'ProbeError', 'ErrorType': type(error).__name__}


def configure(configuration, template, output, credentials, probe=False):
    output = Path(output)
    output.mkdir(parents=True, exist_ok=True)
    plan = build_plan(configuration)
    profile = {**template, 'Scope': plan['Scope'], 'ScopeLimits': plan['ScopeLimits'], 'Review': None}
    for key, value in (('acquisition-plan.json', plan), ('qualification-profile.json', profile)):
        (output / key).write_text(json.dumps(value, indent=2) + '\n', encoding='utf-8')
    if all(len(row['Providers'])==2 and all(key in row for key in ('Currency','Exchange','TimeZoneId')) for row in configuration['Instruments']):
        runtime_assets=[]
        for row in configuration['Instruments']:
            runtime_assets.append({'Symbol':row['Symbol'],'Name':row.get('Exposure',row['Symbol']),'Currency':row['Currency'],'Region':'US listed',
                'AssetClass':row['Kind'],'TradingCalendarId':row['Calendar'],'ProviderSymbols':{provider:row['Symbol'] for provider in row['Providers']},
                'Instrument':{'Id':row['InstrumentId'],'Symbol':row['Symbol'],'Name':row.get('Exposure',row['Symbol']),'Currency':row['Currency'],
                    'Exchange':row['Exchange'],'TimeZoneId':row['TimeZoneId'],'AssetClass':row['Kind'],'TradingCalendarId':row['Calendar']},
                'PriceReconciliation':plan['ReconciliationPolicy']})
        runtime={'DataHub':{'Enabled':False,'InitialHistoryStart':plan['Scope']['From'],'MaxAssets':len(runtime_assets),
            'MarketDataProvider':'TwelveData','AlpacaHistory':{'Feed':'sip','Adjustment':'raw'},'TwelveDataHistory':{'Adjustment':'none'},'Assets':runtime_assets}}
        (output/'appsettings.Certification.json').write_text(json.dumps(runtime,indent=2)+'\n',encoding='utf-8')
    results = [probe_provider(name, credentials) for name in CREDENTIALS] if probe else []
    report = {'ConfigurationSha256': hashlib.sha256(json.dumps(configuration, sort_keys=True).encode()).hexdigest(),
              'CredentialsPresent': {name: all(bool(credentials.get(key)) for key in keys) for name, keys in CREDENTIALS.items()},
              'Probes': results, 'ReleaseEligible': False, 'RequestsPlanned': len(plan['Requests'])}
    (output / 'provider-access.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    return report
