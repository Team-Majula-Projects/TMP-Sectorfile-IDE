"""Geographic coordinate notation, retaining exact spans in the source text."""
from functools import lru_cache
import math
import re

NUMBER = r'[+-]?\d{1,3}(?:[.,]\d+)?'
SYMBOL = r'[+-]?\d{1,3}\s*[°º]\s*\d{1,2}(?:[.,]\d+)?\s*[\'′’](?:\s*\d{1,2}(?:[.,]\d+)?\s*["″”])?'
COLON = r'[+-]?\d{1,3}:\d{1,2}(?::\d{1,2}(?:[.,]\d+)?)?'
DOTTED = r'\d{1,3}\.\d{2}\.\d{2}\.\d{1,3}'
SPACED = r'[+-]?\d{1,3}\s+\d{1,2}(?:[.,]\d+)?(?:\s+\d{1,2}(?:[.,]\d+)?)?'
COMPACT = r'\d{4,10}(?:[.,]\d+)?'
DEGREES = rf'{NUMBER}\s*[°º]'
SPACED_DMS = r'[+-]?\d{1,3}\s+\d{1,2}\s+\d{1,2}(?:[.,]\d+)?'
BODY = f'(?:{DOTTED}|{SYMBOL}|{DEGREES}|{COLON}|{SPACED}|{COMPACT}|{NUMBER})'

@lru_cache(maxsize=100000)
def parse_coordinate(value):
    value = value.strip().upper().replace('−', '-')
    prefix = value[0] if value and value[0] in 'NSEW' else ''
    suffix = value[-1] if value and value[-1] in 'NSEW' else ''
    if prefix and suffix and prefix != suffix:
        raise ValueError('Conflicting hemisphere indicators')
    hemisphere = prefix or suffix
    body = value[len(prefix):len(value)-len(suffix) if suffix else None].strip()
    sign = -1 if body.startswith('-') else 1
    if hemisphere and body.startswith('-'):
        raise ValueError('Use either a sign or a hemisphere indicator, not both')
    unsigned = body.lstrip('+-')
    if re.fullmatch(DOTTED, unsigned):
        d, m, s, ms = unsigned.split('.')
        parts = [float(d), float(m), float(s+'.'+ms)]
    elif hemisphere and re.fullmatch(COMPACT, unsigned):
        whole, *fraction = unsigned.replace(',', '.').split('.')
        if len(whole) == 10 and not fraction:
            parts = [float(whole[:3]), float(whole[3:5]), float(whole[5:7]+'.'+whole[7:])]
            whole = ''
        degree_digits = 2 if hemisphere in 'NS' else 3
        if whole and len(whole) not in (degree_digits+2, degree_digits+4):
            raise ValueError('Invalid compact coordinate')
        if whole:
            parts = [float(whole[:degree_digits]), float(whole[degree_digits:degree_digits+2])]
        if len(whole) == degree_digits+4:
            parts.append(float(whole[-2:]+('.'+fraction[0] if fraction else '')))
        elif fraction:
            parts[1] = float(whole[-2:]+'.'+fraction[0])
    elif re.fullmatch(f'(?:{SYMBOL}|{COLON}|{SPACED})', body):
        parts = [float(n.replace(',', '.')) for n in re.findall(r'\d+(?:[.,]\d+)?', body)]
        if len(parts) > 2 and not parts[1].is_integer():
            raise ValueError('Decimal minutes cannot be combined with seconds')
    elif re.fullmatch(f'(?:{NUMBER}|{DEGREES})', body):
        parts = [abs(float(body.rstrip('°º ').replace(',', '.')))]
    else:
        raise ValueError('Unknown coordinate format')
    if len(parts) > 1 and (parts[1] >= 60 or (len(parts) > 2 and parts[2] >= 60)):
        raise ValueError('Minutes and seconds must be less than 60')
    magnitude = parts[0] + (parts[1]/60 if len(parts)>1 else 0) + (parts[2]/3600 if len(parts)>2 else 0)
    axis = 'lat' if hemisphere in ('N', 'S') else 'lon' if hemisphere else None
    limit = 90 if axis == 'lat' else 180
    if not math.isfinite(magnitude) or magnitude > limit:
        raise ValueError('Coordinate out of range')
    if hemisphere:
        sign = -1 if hemisphere in 'SW' else 1
    return sign*magnitude, axis

@lru_cache(maxsize=65536)
def coordinate_pairs(line):
    line = line.split('//', 1)[0]
    if line.strip().startswith((';', '#')):
        return []
    line = line.replace('−', '-')
    decimal_comma = ';' in line or bool(re.search(r'\d,\d+\s+[+-]?\d+,\d', line))
    number = NUMBER if decimal_comma else r'[+-]?\d{1,3}(?:\.\d+)?'
    token = re.compile(rf'(?<![\w.])(?:[NSEW]\s*{BODY}|{BODY}\s*[NSEW]|{DOTTED}|{SYMBOL}|{DEGREES}|{COLON}|{SPACED_DMS}|{number})(?![\w.])', re.I)
    matches = list(token.finditer(line))
    result = []
    i = 0
    while i+1 < len(matches):
        a, b = matches[i:i+2]
        separator = line[a.end():b.start()]
        if not re.fullmatch(r'[\s;,|/()\[\]]+(?:(?:lat(?:itude)?|lon(?:gitude)?|широта|долгота)\s*[:=]\s*)?', separator, re.I):
            i += 1
            continue
        try:
            av, aa = parse_coordinate(a[0])
            bv, ba = parse_coordinate(b[0])
            for match, which in ((a, 'a'), (b, 'b')):
                label = re.search(r'\b(lat(?:itude)?|lon(?:gitude)?|широта|долгота)\s*[:=]\s*$', line[:match.start()], re.I)
                if label:
                    axis = 'lat' if label[1].lower().startswith(('lat', 'шир')) else 'lon'
                    if which == 'a' and aa is None:
                        aa = axis
                    elif which == 'b' and ba is None:
                        ba = axis
        except ValueError:
            i += 2
            continue
        # Trailing flags such as ;1;0; are not additional coordinates.
        if result and re.fullmatch(r'[+-]?\d+', a[0]) and re.fullmatch(r'[+-]?\d+', b[0]):
            break
        if aa == 'lon' and ba != 'lon':
            lat, lon = bv, av
        elif aa != 'lon' and ba != 'lat':
            lat, lon = av, bv
        else:
            i += 2
            continue
        if -90 <= lat <= 90 and -180 <= lon <= 180:
            result.append((lon, lat, a.start(), b.end()))
            i += 2
        else:
            i += 1
    return result
