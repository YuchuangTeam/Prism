"""Plain JSON on stdin. File data comes exclusively from a verified workspace handle."""
import base64
import csv
import io
import json
import math
import sys
from calendar import monthrange
from datetime import datetime, timedelta


def date_math(args):
    start = datetime.fromisoformat(args['date'])
    month = start.month - 1 + args.get('months', 0)
    year = start.year + args.get('years', 0) + month // 12
    month = month % 12 + 1
    result = start.replace(year=year, month=month, day=min(start.day, monthrange(year, month)[1]))
    result += timedelta(**{k: args[k] for k in ('days', 'hours', 'minutes') if k in args})
    out = dict(display=result.isoformat(), weekday=result.strftime('%A'), isoWeekday=result.isoweekday())
    if 'end' in args:
        seconds = (datetime.fromisoformat(args['end']) - result).total_seconds()
        out.update(seconds=seconds, days=seconds / 86400)
    return out


def convert(args):
    units = [
        dict(mm=.001, cm=.01, m=1, km=1000, ft=.3048, inch=.0254, yd=.9144, mi=1609.344, nmi=1852),
        dict(mm2=1e-6, cm2=1e-4, m2=1, km2=1e6, ha=1e4, acre=4046.8564224, ft2=.09290304),
        dict(mg=.001, g=1, kg=1000, t=1e6, lb=453.59237, oz=28.349523125),
        dict(ms=.001, s=1, min=60, h=3600, day=86400, week=604800),
        dict(ml=.001, l=1, m3=1000, gal=3.785411784),
        {'m/s': 1, 'km/h': 1/3.6, 'mph': .44704, 'kn': 1852/3600},
        dict(bit=.125, b=1, kb=1000, mb=1e6, gb=1e9, tb=1e12, kib=1024, mib=1024**2, gib=1024**3, tib=1024**4),
        dict(j=1, kj=1e3, wh=3600, kwh=3600000, cal=4.184, kcal=4184),
        dict(pa=1, kpa=1000, bar=100000, atm=101325, psi=6894.757293),
    ]
    def unit(key):
        s = args[key].strip().lower().replace('°', '').replace('²','2').replace('³','3')
        return {'in':'inch', 'feet':'ft', 'kmh':'km/h', 'kph':'km/h', 'bytes':'b', 'lbs':'lb',
                '千米':'km','公里':'km','米':'m','厘米':'cm','毫米':'mm','英寸':'inch','千克':'kg',
                '克':'g','磅':'lb','摄氏度':'c','华氏度':'f','小时':'h','分钟':'min','秒':'s'}.get(s,s)
    a, b, v = unit('from'), unit('to'), args['value']
    if a in ('c','k','f') and b in ('c','k','f'):
        c = {'k':v-273.15, 'f':(v-32)*5/9, 'c':v}[a]
        value = {'k':c+273.15, 'f':c*9/5+32, 'c':c}[b]
    else:
        group = next((u for u in units if a in u and b in u), None)
        if not group:
            raise ValueError('Unknown or incompatible units')
        value = v * group[a] / group[b]
    if not math.isfinite(value):
        raise ValueError('Invalid value')
    return dict(value=value, unit=args['to'], display=f"{value:.12g} {args['to']}")


def page(records, offset):
    rows, size = [], 0
    for index, row in enumerate(records):
        if index < offset:
            continue
        row = [f'<{len(v)} bytes>' if isinstance(v,bytes) else v for v in row]
        length = len(json.dumps(row, ensure_ascii=False))
        if length > 16000:
            raise ValueError('Row too long. Select fewer columns or use substr.')
        if size + length > 16000 or len(rows) == 100:
            return dict(rows=rows, truncated=True, nextOffset=index)
        rows.append(row)
        size += length
    return dict(rows=rows, truncated=False)


def query(data, args):
    import sqlite3
    if not data.startswith(b'SQLite format 3\x00') or data[18:20] != b'\x01\x01':
        raise ValueError('Choose a standalone SQLite file without a live WAL.')
    with sqlite3.connect(':memory:') as db:
        db.deserialize(data)
        db.execute('PRAGMA query_only=ON')
        db.execute('PRAGMA trusted_schema=OFF')
        db.execute('PRAGMA temp_store=MEMORY')
        db.execute('PRAGMA hard_heap_limit=100000000')
        db.setlimit(sqlite3.SQLITE_LIMIT_LENGTH, 2_000_000)
        db.setlimit(sqlite3.SQLITE_LIMIT_COLUMN, 128)
        allowed = (sqlite3.SQLITE_SELECT, sqlite3.SQLITE_READ, sqlite3.SQLITE_RECURSIVE)
        def authorize(op, name, function, schema, source):
            if op in allowed or (op == sqlite3.SQLITE_FUNCTION and function not in ('load_extension','writefile','readfile')):
                return sqlite3.SQLITE_OK
            return sqlite3.SQLITE_DENY
        db.set_authorizer(authorize)
        result = db.execute(args['sql'])
        out = page(result, args.get('offset', 0))
        out['columns'] = [c[0][:128] for c in result.description]
        return out


def main(request):
    name, args = request['name'], request['args']
    if name == 'date_math':
        return date_math(args)
    if name == 'convert_units':
        return convert(args)
    data = base64.b64decode(request['data'])
    if name == 'table_read':
        text = data.decode('utf-16' if data.startswith((b'\xff\xfe', b'\xfe\xff')) else 'utf-8-sig')
        default = '\t' if args['path'].lower().endswith('.tsv') else ','
        return page(csv.reader(io.StringIO(text, newline=''), delimiter=args.get('delimiter', default)), args.get('offset', 0))
    if name == 'sqlite_query':
        return query(data, args)
    raise ValueError('Unknown operation')


if __name__ == '__main__':
    try:
        sys.stdout.write(json.dumps(main(json.load(sys.stdin)), ensure_ascii=False, allow_nan=False))
    except Exception as exc:
        sys.stdout.write(json.dumps(dict(error=str(exc)[:300] or 'Invalid data')))
