"""Export an independent modeled US equity session calendar; no provider prices."""
import argparse
import hashlib
import inspect
import json
import exchange_calendars as calendars

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('start')
parser.add_argument('through')
parser.add_argument('new_output')
args = parser.parse_args()
calendar = calendars.get_calendar('XNYS', start=str(int(args.start[:4])-1)+'-01-01', end=args.through)
result = dict(model='exchange_calendars', version=calendars.__version__, calendar='XNYS',
              start=args.start, through=args.through,
              implementationSha256=hashlib.sha256(inspect.getsource(type(calendar)).encode()).hexdigest(),
              sessions=[str(value.date()) for value in calendar.sessions_in_range(args.start, args.through)],
              limitation='Modeled regular-session calendar, independent of price data; not an exchange-issued historical certificate or security lifetime evidence. Check the applicable venue.')
with open(args.new_output, 'x') as output:
    json.dump(result, output, indent=2)
