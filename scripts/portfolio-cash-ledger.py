"""Offline reconstruction of one funded, long-only, non-reinvesting cohort.

Prices must be raw USD observations. Distribution and security qualifications are
separate inputs, never inferred from an absent event. This is a cash/receivable
journal, not the host's gross reinvest-at-ex-close asset index.
"""
import argparse
from datetime import date, timedelta
from decimal import Decimal, localcontext
import hashlib
import json
from pathlib import Path


def number(value, positive=False):
    result = Decimal(str(value))
    if not result.is_finite() or result < 0 or positive and result == 0:
        raise ValueError('Finite nonnegative values, or positive prices/ratios, required')
    return result


def render(value):
    return format(value.normalize(), 'f') if value else '0'


def day(value):
    if not isinstance(value, str) or date.fromisoformat(value).isoformat() != value:
        raise ValueError('Canonical ISO calendar date required')
    return value


def load_verified(path):
    path = Path(path).resolve()
    request = json.loads(path.read_text())
    seen = set()
    for source in request['sources']:
        identity = source['id']
        original = (path.parent / source['path']).resolve()
        if identity in seen or not original.is_relative_to(path.parent) or not original.is_file():
            raise ValueError('Duplicate, escaped or absent original source')
        if hashlib.sha256(original.read_bytes()).hexdigest() != source['sha256'].lower():
            raise ValueError('Original source bytes changed: ' + identity)
        seen.add(identity)
    if not seen:
        raise ValueError('Original source evidence required')
    request['sourceIds'] = sorted(seen)
    return request


def run(request):
    with localcontext() as context:
        context.prec = 40
        return _run(request)


def _run(request):
    if request['temporalMode'] != 'HistoricalReconstruction':
        raise ValueError('This offline path cannot certify strict observed-as-of inputs')
    if request['priceBasis'] not in ('Raw', 'RawNominalEquivalentReconstruction'):
        raise ValueError('Dividend-adjusted or undeclared execution prices are refused')
    if request.get('currency', 'USD') != 'USD':
        raise ValueError('Only qualified USD cohorts are supported')
    capital = number(request['capital'], positive=True)
    fee = number(request['costBps']) / 10000
    if fee >= 1:
        raise ValueError('Transaction cost must be below 100 percent')
    sessions = [day(d) for d in request['sessions']]
    if len(sessions) < 2 or sessions != sorted(set(sessions)):
        raise ValueError('Unique ordered trading sessions required')
    decision, entry, exit_date = [day(request[k]) for k in ['decisionDate', 'entryDate', 'exitDate']]
    if decision not in sessions or entry not in sessions or exit_date not in sessions:
        raise ValueError('Every trading boundary must be in the calendar')
    if sessions.index(entry) != sessions.index(decision) + 1 or exit_date < entry:
        raise ValueError('Entry must follow the signal; exit must not precede entry')
    trading = sessions[sessions.index(entry):sessions.index(exit_date) + 1]
    if request.get('holdingSessions', len(trading)) != len(trading):
        raise ValueError('Holding length differs from the registered horizon')
    holdings = request['holdings']
    if not holdings or len(holdings) != len(set(holdings)):
        raise ValueError('Unique nonempty holdings required')
    sources = set(request['sourceIds'])

    def bound(refs):
        if not refs or not set(refs) <= sources:
            raise ValueError('Unbound source evidence')

    prices, positions = {}, {}
    for symbol in holdings:
        qualification = request['qualification'][symbol]
        if any(qualification.get(k) is not True for k in ['prices', 'distributions', 'continuity']):
            raise ValueError('Unqualified held member: ' + symbol)
        bound(qualification['sources'])
        rows = request['prices'][symbol]
        if [r['session'] for r in rows] != trading:
            raise ValueError('Every required daily price must exist exactly once: ' + symbol)
        prices[symbol] = {r['session']: (number(r['open'], True), number(r['close'], True)) for r in rows}
        positions[symbol] = {'quantity': Decimal(0), 'securityId': qualification.get('securityId', symbol)}
    actions, identifiers, cash_terms = {}, set(), set()
    for event in request['actions']:
        event_date = day(event['date'])
        if event['id'] in identifiers or event['symbol'] not in holdings:
            raise ValueError('Duplicate event identity or unexpected security')
        identifiers.add(event['id']); bound(event['sources'])
        if event['kind'] == 'CashDividend':
            number(event['amount'])
            terms = (event['symbol'], event_date, event.get('payDate'), number(event['amount']))
            if terms in cash_terms:
                raise ValueError('Repeated cash terms require one explicit aggregate event')
            cash_terms.add(terms)
            if day(event.get('payDate')) < event_date:
                raise ValueError('Payment cannot precede the entitlement')
        elif event['kind'] in ('Split', 'Continuity'):
            number(event['ratio'], True)
            if event['kind'] == 'Continuity' and (not event.get('predecessor') or not event.get('successor')):
                raise ValueError('Explicit predecessor/successor required')
        else:
            raise ValueError('Unsupported corporate action requires separate qualification')
        if entry <= event_date <= exit_date and event_date not in trading:
            raise ValueError('Entitlement/split must be a priced trading session')
        actions.setdefault(event_date, []).append(event)
    if any(sum(e['kind'] in ('Split', 'Continuity') and e['symbol'] == symbol for e in group) > 1
           for group in actions.values() for symbol in holdings):
        raise ValueError('Competing quantity events are ambiguous')
    cash, costs, receivables = capital, Decimal(0), {}
    journal, transactions = [], []
    dates = sorted(set(trading) | {e['payDate'] for group in actions.values() for e in group
                                  if e['kind'] == 'CashDividend' and entry < e['date'] <= exit_date})
    first, last = date.fromisoformat(entry), date.fromisoformat(dates[-1])
    dates = [(first + timedelta(days=i)).isoformat() for i in range((last - first).days + 1)]
    for current in dates:
        for event in actions.get(current, []):
            if entry < current <= exit_date and event['kind'] == 'CashDividend':
                amount = positions[event['symbol']]['quantity'] * number(event['amount'])
                receivables[event['id']] = {'amount': amount, 'payDate': event['payDate'], 'symbol': event['symbol']}
                transactions.append({'date': current, 'kind': 'Entitlement', 'eventId': event['id'],
                                     'symbol': event['symbol'], 'amount': render(amount), 'sources': event['sources']})
        for event in actions.get(current, []):
            if entry <= current <= exit_date and event['kind'] in ('Split', 'Continuity'):
                position = positions[event['symbol']]
                if event['kind'] == 'Continuity':
                    if position['securityId'] != event['predecessor']:
                        raise ValueError('Predecessor security identity mismatch')
                    position['securityId'] = event['successor']
                position['quantity'] *= number(event['ratio'], True)
                transactions.append({'date': current, 'kind': event['kind'], 'eventId': event['id'],
                                     'symbol': event['symbol'], 'ratio': event['ratio'], 'sources': event['sources']})
        for identity, entitlement in list(receivables.items()):
            if entitlement['payDate'] == current:
                cash += entitlement['amount']
                transactions.append({'date': current, 'kind': 'CashDividend', 'eventId': identity,
                                     'symbol': entitlement['symbol'], 'amount': render(entitlement['amount'])})
                del receivables[identity]
        if current == entry:
            allocation = capital / len(holdings)
            for symbol in holdings:
                notional = allocation / (1 + fee)
                quantity = notional / prices[symbol][current][0]
                charge = notional * fee
                positions[symbol]['quantity'] = quantity
                cash -= notional + charge; costs += charge
                transactions.append({'date': current, 'kind': 'Buy', 'symbol': symbol,
                                     'quantity': render(quantity), 'notional': render(notional), 'fee': render(charge)})
        if current == exit_date:
            for symbol in holdings:
                quantity = positions[symbol]['quantity']
                notional = quantity * prices[symbol][current][1]
                charge = notional * fee
                cash += notional - charge; costs += charge
                positions[symbol]['quantity'] = Decimal(0)
                transactions.append({'date': current, 'kind': 'Sell', 'symbol': symbol,
                                     'quantity': render(quantity), 'notional': render(notional), 'fee': render(charge)})
        if abs(cash) < Decimal('1e-30'): cash = Decimal(0)
        if cash < 0: raise ValueError('Self-financing violation')
        valuation_session = max(d for d in trading if d <= current)
        market_value = sum((p['quantity'] * prices[symbol][valuation_session][1] for symbol, p in positions.items()), Decimal(0)) if current <= exit_date else Decimal(0)
        valuation_status = ('CashOnlyAfterLiquidation' if current > exit_date else
                            'PricedTradingClose' if current in trading else 'MarketClosedPreviousClose')
        receivable = sum((r['amount'] for r in receivables.values()), Decimal(0))
        journal.append({'date': current, 'valuationSession': valuation_session, 'valuationStatus': valuation_status, 'cash': render(cash), 'marketValue': render(market_value),
                        'receivable': render(receivable), 'nav': render(cash + market_value + receivable),
                        'positions': {symbol: {'quantity': render(p['quantity']), 'securityId': p['securityId']} for symbol, p in positions.items()}})
    exit_row = next(row for row in journal if row['date'] == exit_date)
    if receivables or any(p['quantity'] for p in positions.values()):
        raise ValueError('Unsettled terminal journal')
    if abs(cash - Decimal(exit_row['nav'])) > Decimal('1e-25'):
        raise ValueError('Settlement changed wealth without an external cashflow')
    return {'status': 'ReconciledHistoricalCohort', 'temporalMode': request['temporalMode'],
            'exitNav': exit_row['nav'], 'exitCash': exit_row['cash'], 'exitReceivable': exit_row['receivable'],
            'netReturn': render(Decimal(exit_row['nav']) / capital - 1), 'settledCash': render(cash),
            'settlementDate': dates[-1], 'transactionCosts': render(costs), 'journal': journal, 'transactions': transactions,
            'scope': 'One funded cohort; gross dividends, no reinvestment, tax, cash interest or observed fills; not a continuous-strategy or prospective certificate.'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    if args.output.exists():
        raise ValueError('Refuse to overwrite an existing result')
    request = load_verified(args.input)
    result = run(request)
    result['inputSha256'] = hashlib.sha256(args.input.read_bytes()).hexdigest()
    result['producerSha256'] = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    with args.output.open('x') as stream:
        json.dump(result, stream, indent=2); stream.write('\n')


if __name__ == '__main__':
    main()
