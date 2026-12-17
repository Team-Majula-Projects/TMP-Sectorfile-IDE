"""Batch Aurora formatting and PZ-90.11 to WGS-84 (G1150).

Inverse of WGS_84_G1150_To_PZ_1990_11_CIS, coordinate-frame convention:
https://blogs.esri-cis.com/wp-content/uploads/2020/12/geographic_transformations_gost.pdf
No epoch propagation is applied; height is ellipsoidal, in metres.
"""
import math
import json
import re
from coordinates import coordinate_pairs

def aurora_coordinate(value,latitude):
    total=round(abs(value)*3600000)
    degrees,remainder=divmod(total,3600000)
    minutes,remainder=divmod(remainder,60000)
    seconds,millis=divmod(remainder,1000)
    prefix=('N' if value>=0 else 'S') if latitude else ('E' if value>=0 else 'W')
    return f'{prefix}{degrees:03}.{minutes:02}.{seconds:02}.{millis:03}'

def to_cartesian(lon,lat,height,a,rf):
    f=1/rf;e2=f*(2-f)
    lon,lat=math.radians(lon),math.radians(lat)
    n=a/math.sqrt(1-e2*math.sin(lat)**2)
    return ((n+height)*math.cos(lat)*math.cos(lon),
            (n+height)*math.cos(lat)*math.sin(lon),
            (n*(1-e2)+height)*math.sin(lat))

def from_cartesian(x,y,z,a,rf):
    f=1/rf;e2=f*(2-f)
    p=math.hypot(x,y)
    lat=math.atan2(z,p*(1-e2))
    for _ in range(20):
        n=a/math.sqrt(1-e2*math.sin(lat)**2)
        next_lat=math.atan2(z+e2*n*math.sin(lat),p)
        if abs(next_lat-lat)<1e-14:
            lat=next_lat;break
        lat=next_lat
    return math.degrees(math.atan2(y,x)),math.degrees(lat)

def pz90_to_wgs84(lon,lat,height=0):
    xyz=to_cartesian(lon,lat,height,6378136,298.25784)
    rx,ry,rz=(math.radians(v/3600) for v in (-.00230,.00354,-.00421))
    scale=1-.008e-6
    matrix=[[scale,scale*rz,-scale*ry],[-scale*rz,scale,scale*rx],[scale*ry,-scale*rx,scale]]
    shifts=(-.013,.106,.022)
    # Solve forward WGS->PZ matrix exactly for the inverse direction.
    rows=[matrix[i]+[xyz[i]-shifts[i]] for i in range(3)]
    for i in range(3):
        divisor=rows[i][i]
        rows[i]=[v/divisor for v in rows[i]]
        for j in range(3):
            if j==i:continue
            factor=rows[j][i]
            rows[j]=[v-factor*w for v,w in zip(rows[j],rows[i])]
    return from_cartesian(*(row[3] for row in rows),6378137,298.257223563)

def parse_coordinate_input(text):
    text=text.translate(str.maketrans({'Е':'E','е':'E','Н':'N','−':'-'})).strip()
    points=[];formats=set()
    def add(lon,lat):
        lon,lat=float(lon),float(lat)
        if not math.isfinite(lon+lat) or not (-180<=lon<=180 and -90<=lat<=90):
            raise ValueError('Coordinate outside latitude/longitude bounds')
        points.append((lon,lat))
    if text.startswith(('{','[')):
        try:data=json.loads(text)
        except json.JSONDecodeError as error:raise ValueError('Invalid GeoJSON') from error
        def coordinates(value):
            if isinstance(value,list) and len(value)>=2 and all(isinstance(v,(int,float)) for v in value[:2]):add(*value[:2])
            elif isinstance(value,list):
                for item in value:coordinates(item)
            else:raise ValueError('Invalid GeoJSON coordinates')
        def geometry(item):
            if isinstance(item,list):coordinates(item);return
            if not isinstance(item,dict):raise ValueError('Invalid GeoJSON geometry')
            if item.get('crs'):raise ValueError('GeoJSON with an explicit CRS requires conversion to WGS-84 first')
            if item.get('type')=='FeatureCollection':
                for child in item.get('features',[]):geometry(child)
            elif item.get('type')=='Feature':geometry(item.get('geometry'))
            elif item.get('type')=='GeometryCollection':
                for child in item.get('geometries',[]):geometry(child)
            else:coordinates(item.get('coordinates'))
        geometry(data);formats.add('GeoJSON (longitude, latitude)')
    elif re.match(r'^(POINT|LINESTRING|POLYGON|MULTIPOINT|MULTILINESTRING|MULTIPOLYGON)\s*\(',text,re.I):
        for pair in re.findall(r'([+-]?\d+(?:\.\d+)?)\s+([+-]?\d+(?:\.\d+)?)(?=\s*[,\)])',text):add(*pair)
        formats.add('WKT (longitude, latitude)')
    else:
        for number,line in enumerate(text.splitlines(),1):
            if not line.strip() or line.lstrip().startswith('//'):continue
            if re.fullmatch(r'\s*(latitude|lat|широта)\s*[,;\t]\s*(longitude|lon|долгота)\s*',line,re.I):continue
            pairs=coordinate_pairs(line)
            if not pairs:raise ValueError(f'Line {number}: no valid coordinate pair')
            for lon,lat,_,_ in pairs:add(lon,lat)
            if re.search(r'[NSEW]\d{3}\.\d{2}\.\d{2}\.\d{3}',line,re.I):formats.add('Aurora')
            elif re.search(r'\d{6,7}(?:[.,]\d+)?\s*[NSEW]',line,re.I):formats.add('Compact DMS')
            elif re.search(r'[°º\'′″"]|\d{1,3}:\d{2}|\d{2,3}\.\d{2}\.\d{2}',line):formats.add('DMS / degrees and minutes')
            else:formats.add('Decimal degrees')
    if not points:raise ValueError('Enter at least one coordinate pair')
    return points,', '.join(sorted(formats))

def convert_coordinates(text,source='WGS84',height=0):
    if source not in ('WGS84','PZ90.11'):raise ValueError('Unknown coordinate system')
    if not math.isfinite(height):raise ValueError('Height must be finite')
    result=[]
    points,_=parse_coordinate_input(text)
    for lon,lat in points:
        if source=='PZ90.11':lon,lat=pz90_to_wgs84(lon,lat,height)
        result.append(f'{aurora_coordinate(lat,True)};{aurora_coordinate(lon,False)};')
    if not result:raise ValueError('Enter at least one coordinate pair')
    return '\n'.join(result)+'\n'

def geo_to_tfl(text,default_color='APRON'):
    """Join unordered segments without creating links across gaps or branches."""
    blocks=[];segments=[];current_color=None
    def flush():
        nonlocal segments
        if not segments:return
        adjacency={};positions={}
        for index,(a,b) in enumerate(segments):
            for point in (a,b):
                positions[point]=point
                adjacency.setdefault(point,[]).append(index)
        if any(len(edges)>2 for edges in adjacency.values()):
            raise ValueError('Branching GEO lines cannot form a polygon')
        unused=set(range(len(segments)))
        while unused:
            component=set();pending=[next(iter(unused))]
            while pending:
                edge=pending.pop()
                if edge in component:continue
                component.add(edge)
                for point in segments[edge]:pending.extend(e for e in adjacency[point] if e not in component)
            endpoints=[p for p,edges in adjacency.items() if len(edges)==1 and edges[0] in component]
            point=endpoints[0] if endpoints else segments[min(component)][0]
            chain=[point]
            remaining=set(component)
            while remaining:
                edge=next((e for e in adjacency[point] if e in remaining),None)
                if edge is None:raise ValueError('Disconnected polygon chain')
                remaining.remove(edge)
                a,b=segments[edge];point=b if point==a else a
                chain.append(point)
            unused-=component
            if chain[-1]==chain[0]:chain.pop()
            if len(set(chain))<3:raise ValueError('A TFL polygon needs at least three distinct vertices')
            color=current_color or default_color
            if not color.startswith(('#','$','0x','%')):color='<'+color.strip('<>')+'>'
            blocks.append(f'STATIC;{color};1;{color};\n'+''.join(
                f'{aurora_coordinate(lat,True)};{aurora_coordinate(lon,False)};\n' for lon,lat in chain))
        segments=[]
    for number,raw in enumerate(text.splitlines(),1):
        row=raw.strip()
        if not row:continue
        if row.startswith('//'):
            flush();current_color=None;continue
        fields=row.split('//',1)[0].split(';')
        if len(fields)>=4:
            first=coordinate_pairs(';'.join(fields[:2]))
            second=coordinate_pairs(';'.join(fields[2:4]))
            pairs=first+second
            tail=fields[4].strip() if len(fields)>4 else ''
        else:
            pairs=coordinate_pairs(row)
            tail=row.split('//',1)[0][pairs[-1][3]:].strip('; \t') if pairs else ''
        if len(pairs)!=2:raise ValueError(f'Line {number}: expected two coordinate pairs')
        color=tail or default_color
        if current_color is not None and color!=current_color:flush()
        current_color=color
        a,b=[(round(lon,10),round(lat,10)) for lon,lat,_,_ in pairs]
        if a==b:raise ValueError(f'Line {number}: zero-length segment')
        segments.append((a,b))
    flush()
    if not blocks:raise ValueError('Enter GEO segments')
    return ''.join(blocks)

def tfl_to_geo(text):
    lines=[];vertices=[];color='APRON'
    def flush():
        nonlocal vertices
        if not vertices:return
        if len(vertices)>1 and vertices[-1]==vertices[0]:vertices.pop()
        if len(set(vertices))<3:raise ValueError('A TFL polygon needs at least three distinct vertices')
        lines.append('// Converted polygon')
        pairs=[f'{aurora_coordinate(lat,True)};{aurora_coordinate(lon,False)};' for lon,lat in vertices]
        for a,b in zip(pairs,pairs[1:]+pairs[:1]):lines.append(a+b+color+';')
        vertices=[]
    for number,raw in enumerate(text.splitlines(),1):
        row=raw.split('//',1)[0].strip()
        if not row:continue
        fields=row.rstrip(';').split(';')
        if len(fields)>=4:
            flush()
            color=(fields[3].strip() or fields[1].strip()).strip('<>')
            continue
        pairs=coordinate_pairs(row)
        if len(pairs)!=1:raise ValueError(f'Line {number}: expected a TFL header or one coordinate pair')
        lon,lat,_,_=pairs[0];vertices.append((round(lon,10),round(lat,10)))
    flush()
    if not lines:raise ValueError('Enter TFL polygons')
    return '\n'.join(lines)+'\n'
