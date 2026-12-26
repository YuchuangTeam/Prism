"""Private Python worker. Its stdin and stdout contain exactly one JSON value."""
import base64
import io
import json
import re
import ssl
import sys

sys.path.append(sys.argv[1])


def sandbox(code):
    import quickjs
    # No Python callbacks, module loader, DOM, subprocesses, sockets or filesystem.
    vm = quickjs.Context()
    vm.set_memory_limit(32 * 1024 * 1024)
    vm.set_max_stack_size(384 * 1024)
    vm.set_time_limit(3)
    source = """(function(src) {
        const out=[], render=JSON.stringify, str=String;
        globalThis.print=(...args)=>out.push(args.join(' '));
        globalThis.console={log:print};
        const result=(0,eval)(src);
        if(result!==undefined)out.push(typeof result==='object'?render(result):str(result));
        return out.join('\\n').slice(0,16000);
    })(""" + json.dumps(code) + ")"
    try:
        return dict(output=vm.eval(source))
    except quickjs.JSException as exc:
        return dict(error=str(exc)[:800])


def database(request):
    db, query = request['service'], request['sql'].strip().removesuffix(';')
    if not re.match(r'(?i)^select\b', query) or re.search(
            r'(?i);|/\*|--|#|\b(into|outfile|dumpfile|load_file|for\s+update|pg_read_file|pg_read_binary_file|lo_export)\b', query):
        return dict(error='SELECT')
    pg = db['kind'] == 'postgres'
    tls = ssl.create_default_context() if db['tls'] else False
    options = dict(host=db['host'], port=db['port'], database=db['model'],
                   user=db['account'], password=db['secret'])
    if pg:
        import pg8000.dbapi
        conn = pg8000.dbapi.connect(**options, ssl_context=tls, timeout=12,
                                    startup_params={'statement_timeout': '10000', 'default_transaction_read_only': 'on'})
    else:
        import pymysql
        conn = pymysql.connect(**options, ssl=tls, connect_timeout=10, read_timeout=12,
                               cursorclass=pymysql.cursors.SSCursor, local_infile=False)
    try:
        cur = conn.cursor()
        if pg:
            cur.execute("SET TRANSACTION READ ONLY")
            cur.execute("DECLARE prism_result NO SCROLL CURSOR FOR " + query)
            cur.execute("FETCH FORWARD 101 FROM prism_result")
        else:
            cur.execute("START TRANSACTION READ ONLY")
            cur.execute(query)
        columns = [str(col[0])[:128] for col in cur.description[:100]]
        rows, size = [], 0
        for row in cur.fetchmany(101):
            values = [v if v is None or isinstance(v,(int,bool)) else str(v)[:1024] for v in row[:100]]
            size += len(json.dumps(values, ensure_ascii=False))
            if len(rows) == 100 or size > 16000:
                return dict(columns=columns, rows=rows, truncated=True)
            rows.append(values)
        return dict(columns=columns, rows=rows, truncated=len(cur.description)>100)
    finally:
        conn.close()


def edit_image(request):
    from PIL import Image, ImageOps, ImageEnhance, ImageFilter
    args = request['args']
    if 'bytes' not in request:
        from PIL import ImageDraw, ImageFont
        from pathlib import Path
        import os
        width, height = args.get('width', 1024), args.get('height', 1024)
        if not 1 <= width <= 4096 or not 1 <= height <= 4096:
            raise ValueError()
        canvas = Image.new('RGBA', (width,height), args.get('background', '#ffffff'))
        draw = ImageDraw.Draw(canvas)
        fonts = Path(os.environ['SystemRoot']) / 'Fonts'
        for layer in args['layers']:
            shape, color, x, y = (layer[k] for k in ('shape','color','x','y'))
            x2, y2 = x+layer.get('width',0), y+layer.get('height',0)
            size = layer.get('size',24 if shape=='text' else 2)
            if not 1 <= size <= 512 or any(abs(v)>8192 for v in (x,y,x2,y2)):
                raise ValueError()
            if shape == 'text':
                if len(layer['text'])>512:
                    raise ValueError()
                font = ImageFont.truetype(str(fonts/('msyh.ttc' if (fonts/'msyh.ttc').exists() else 'segoeui.ttf')),size=size)
                draw.text((x,y),layer['text'],font=font,fill=color)
            elif shape == 'line':
                draw.line((x,y,x2,y2),fill=color,width=size)
            elif shape == 'ellipse':
                draw.ellipse((x,y,x2,y2),fill=color)
            elif shape == 'rectangle':
                draw.rectangle((x,y,x2,y2),fill=color)
        canvas.save(request['target'],'PNG')
        return dict(width=width,height=height)
    with Image.open(io.BytesIO(base64.b64decode(request['bytes']))) as src:
        if src.width * src.height > 24000000:
            raise ValueError()
        im = ImageOps.exif_transpose(src).convert('RGBA')
    x, y = args.get('x', 0), args.get('y', 0)
    w, h = args.get('width', im.width-x), args.get('height', im.height-y)
    if min(x, y) < 0 or min(w, h) <= 0 or x+w > im.width or y+h > im.height:
        raise ValueError()
    im = im.crop((x,y,x+w,y+h))
    if 'rotate' in args:
        im = im.rotate(-args['rotate'] % 360, resample=Image.Resampling.BICUBIC, expand=True)
    if 'flip' in args:
        im = (ImageOps.mirror if args['flip']=='horizontal' else ImageOps.flip)(im)
    effect = args.get('effect')
    if effect in ('grayscale','invert'):
        rgb = im.convert('RGB')
        next_image = (ImageOps.grayscale if effect=='grayscale' else ImageOps.invert)(rgb).convert('RGBA')
        next_image.putalpha(im.getchannel('A'))
        im = next_image
    elif effect:
        im = im.filter(ImageFilter.BLUR if effect=='blur' else ImageFilter.SHARPEN)
    for field, filter_type in [('brightness', ImageEnhance.Brightness), ('contrast', ImageEnhance.Contrast)]:
        if field in args:
            if not 0 <= args[field] <= 300:
                raise ValueError()
            im = filter_type(im).enhance(args[field]/100)
    im.save(request['target'], 'PNG')
    return dict(width=im.width, height=im.height)


try:
    request = json.load(sys.stdin)
    kind = request['kind']
    if kind == 'sandbox':
        result = sandbox(request['code'])
    elif kind == 'edit':
        result = edit_image(request)
    elif kind == 'database':
        result = database(request)
    else:
        raise ValueError()
    print(json.dumps(result, ensure_ascii=False, allow_nan=False))
except Exception as exc:
    # Driver messages can contain connection strings, SQL and credentials.
    print(json.dumps(dict(error=type(exc).__name__)))
