"""Conservative sector syntax diagnostics with source ranges."""
from dataclasses import dataclass
from pathlib import Path
import re
from coordinates import parse_coordinate

@dataclass(frozen=True)
class Problem:
    line: int
    start: int
    end: int
    message: str
    severity: str = 'error'

POINT_OFFSETS = {'.fix':1, '.ndb':2, '.vor':2, '.apt':3, '.ap':3,
                 '.gts':2, '.txi':2, '.vfi':2, '.elev':1}
TRACKS = {'.fir','.artcc','.hartcc','.lartcc','.airspace','.hairspace','.lairspace',
          '.mva','.awl','.awh','.lairway','.hairway'}
GEO = {'.geo','.rwy','.txo','.txc','.stp','.apr','.pier','.bld','.danger',
       '.restrict','.restricted','.prohibit','.prohibited'}
SECTIONS = {'FIXES':'.fix','NDB':'.ndb','VOR':'.vor','AIRPORT':'.apt','AIRPORTS':'.apt',
            'GATES':'.gts','TAXIWAY':'.txi','VFRFIX':'.vfi','ELEVATION':'.elev',
            'GEO':'.geo','FILLCOLOR':'.tfl','ARTCC':'.artcc','AIRSPACE':'.airspace',
            'ARTCC LOW':'.lartcc','ARTCC HIGH':'.hartcc','AIRSPACE LOW':'.lairspace',
            'AIRSPACE HIGH':'.hairspace','MVA':'.mva','LOW AIRWAY':'.awl','HIGH AIRWAY':'.awh',
            'RUNWAY':'.rw','DEFINE':'.def'}
STANDARD_COLORS={'APRON','BUILDING','COAST','DANGER','PIER','PROHIBIT','RESTRICT',
                 'RUNWAY','STOPBAR','TAXI_CENTER','TAXIWAY'}

def check_syntax(path, text, bases=(), references=None, colors=None):
    path=Path(path)
    problems=[]
    if path.suffix.lower() in ('.plf','.txt'):
        problems.append(Problem(1,0,1,'PLF and TXT formats are not recommended. Use a supported sector format such as TFL or GEO.', 'warning'))
    section=''
    seen_sections={}
    polygon_line=None
    polygon_count=0
    known_colors=STANDARD_COLORS|{name.strip('<>').upper() for name in colors or {}}
    definition_section=path.suffix.lower()=='.def'
    for raw in text.splitlines():
        row=raw.split('//',1)[0].strip()
        if row.startswith('['):definition_section=row.upper()=='[DEFINE]'
        elif definition_section and ';' in row and not row.startswith(';'):
            known_colors.add(row.split(';',1)[0].strip().upper())
    def report(number,start,end,message):
        problem=Problem(number,start,max(start+1,end),message)
        if problem not in problems:
            problems.append(problem)
    def finish_polygon():
        if polygon_line and polygon_count<3:
            report(*polygon_line, 'A polygon requires at least three vertices')
    for number,raw in enumerate(text.splitlines(),1):
        line=raw.split('//',1)[0]
        stripped=line.strip()
        if not stripped or stripped.startswith(';'):
            continue
        if stripped.startswith('['):
            finish_polygon();polygon_line=None;polygon_count=0
            if not re.fullmatch(r'\[[^\[\]]+\]',stripped):
                report(number,0,len(line),'Invalid section header')
            section=stripped.strip('[]').upper()
            if re.fullmatch(r'\[[^\[\]]+\]',stripped):
                if section in seen_sections:
                    report(number,line.index('['),line.rindex(']')+1,
                           f'Duplicate section [{section}]; first declared on line {seen_sections[section]}')
                else:
                    seen_sections[section]=number
            continue
        extension=SECTIONS.get(section,'') if path.suffix.lower()=='.isc' else path.suffix.lower()
        fields=list(re.finditer(r'([^;]*)(?:;|$)',line))
        if fields and not fields[-1][1]:fields.pop()
        values=[f[1].strip() for f in fields]
        colour_fields=[]
        if extension=='.def' and len(values)>1:
            colour_fields=[1]
        elif extension in ('.tfl','.fcl','.plf') and len(values)>=4:
            colour_fields=[1,3]
        elif extension in GEO and len(values)>=5 and values[0].upper()!='F':
            colour_fields=[4]
        for index in colour_fields:
            colour=values[index]
            if extension=='.geo' and re.fullmatch(r'(?:#[0-9a-f]+|\$[0-9a-f]+|0x[0-9a-f]+)',colour.strip('<>'),re.I):
                report(number,fields[index].start(1),fields[index].end(1),'HEX colours are not allowed in GEO. Use a named colour from DEFINE.')
                continue
            invalid=False
            if colour.startswith('#'):
                invalid=not bool(re.fullmatch(r'#[0-9a-f]{6}(?:[0-9a-f]{2})?',colour,re.I))
            elif colour.startswith('%'):
                invalid=not bool(re.fullmatch(r'%\d{1,3}:%?\d{1,3}:%?\d{1,3}',colour))
                if not invalid:
                    invalid=any(int(n.lstrip('%'))>255 for n in colour[1:].split(':'))
            elif colour.startswith('$'):
                invalid=not bool(re.fullmatch(r'\$[0-9a-f]{6}(?:[0-9a-f]{2})?',colour,re.I))
            elif colour.lower().startswith('0x'):
                invalid=not bool(re.fullmatch(r'0x[0-9a-f]{6}',colour,re.I))
            else:
                if colour.strip('<>').upper() not in known_colors:
                    report(number,fields[index].start(1),fields[index].end(1),f'Unknown colour: {colour}')
            if extension in ('.tfl','.fcl','.plf') and not colour.startswith(('#','%','$','0x')):
                if not re.fullmatch(r'<[A-Za-z_][A-Za-z0-9_.-]*>', colour):
                    report(number,fields[index].start(1),fields[index].end(1),
                           'Named polygon colour must use angle brackets, for example <BUILDING>')
            if invalid:
                report(number,fields[index].start(1),fields[index].end(1),'Invalid colour: expected HEX or RGB components in the range 0–255')
        if values and values[0].upper()=='F' and len(values)<=2:
            reference=values[1].strip('"') if len(values)>1 else ''
            if not reference:
                report(number,0,len(line),'A file name is required after F;')
            elif not any((base/reference.replace('\\','/')).is_file() for base in [path.parent,*bases]):
                report(number,fields[1].start(1),fields[1].end(1),f'File not found: {reference}')
            continue
        if extension in ('.apt','.ap'):
            if not values or not re.fullmatch(r'[A-Za-z0-9]{4}',values[0]):
                report(number,0,fields[0].end(1) if fields else len(line),'Airport identifier must contain four letters or digits')
            for index,label in ((1,'Elevation'),(2,'Transition altitude')):
                if index<len(values) and values[index] and not re.fullmatch(r'[+-]?\d+(?:\.\d+)?',values[index]):
                    report(number,fields[index].start(1),fields[index].end(1),f'{label} must be a number in feet, empty, or 0')
            if len(values)<=5 or not values[5]:
                report(number,0,len(line),'Airport name is required')
            elif len(values[5])>50:
                report(number,fields[5].start(1),fields[5].end(1),'Airport name must not exceed 50 characters')
            for index,allowed,label in ((6,('1','2'),'Hide flag: use 1 (Hide) or 2 (Show)'),
                                       (7,('0','1','2','3','4'),'Airport type must be between 0 and 4')):
                if len(values)>index and values[index] and values[index] not in allowed:
                    report(number,fields[index].start(1),fields[index].end(1),label)
        offsets=[]
        if extension in POINT_OFFSETS:
            offsets=[POINT_OFFSETS[extension]]
        elif extension in TRACKS:
            if values and values[0].upper() in ('T','L'):
                offsets=[2]
                if len(values)>1 and (re.match(r'^[NSEW]\s*\d', values[1], re.I) or re.fullmatch(r'[+-]?\d+(?:\.\d+)?',values[1])):
                    offsets=[1]
            else:
                report(number,0,len(line),'Expected T; for a track or L; for a label')
        elif extension in ('.tfl','.fcl','.plf'):
            if len(values)>=4:
                finish_polygon();polygon_line=(number,0,len(line));polygon_count=0
                try:
                    if float(values[2])<0:raise ValueError()
                except ValueError:
                    report(number,fields[2].start(1),fields[2].end(1),'Stroke width must be a non-negative number')
            else:
                offsets=[0];polygon_count+=1
                if polygon_line is None:
                    report(number,0,len(line),'A polygon header is required before its vertices')
        elif extension in GEO:
            if values and values[0].upper()=='STATIC':
                continue
            offsets=[0,2] if len(values)>=4 else [0]
        elif extension=='.rw':
            offsets=[7,9]
        elif extension in ('.sid','.str'):
            offsets=[3] if len(values)>4 and re.fullmatch(r'[A-Za-z]{4}',values[0]) else [0]
        elif extension=='.vrt':
            offsets=[1 if values and values[0].isdigit() else 2]
        elif extension=='.hold':
            offsets=[1]
        if offsets and not stripped.endswith(';'):
            report(number,len(line.rstrip())-1,len(line),'A data row must end with a semicolon')
        for offset in offsets:
            for axis,index,limit in (('latitude',offset,90),('longitude',offset+1,180)):
                if index>=len(fields) or not values[index]:
                    report(number,0,len(line),f'Missing required field: {axis}')
                    continue
                token=values[index]
                if re.fullmatch(r'[A-Za-z_][A-Za-z0-9_.-]*',token) and not re.match(r'^[NSEW]\d',token,re.I):
                    if references is not None and token.upper() not in references:
                        report(number,fields[index].start(1),fields[index].end(1),f'Reference point not found: {token}')
                    continue
                try:
                    value,direction=parse_coordinate(token)
                    if abs(value)>limit or (axis=='latitude' and direction=='lon') or (axis=='longitude' and direction=='lat'):
                        raise ValueError('Latitude and longitude are reversed or out of range')
                except ValueError as error:
                    report(number,fields[index].start(1),fields[index].end(1),f'{axis.capitalize()}: {error}')
        if not offsets and extension not in ('.clr','.def','.atc','.atis','.cpr','.loa','.sym'):
            for match in re.finditer(r'\b[NSEW]\d[\d.]*',line,re.I):
                try:parse_coordinate(match[0])
                except ValueError as error:report(number,match.start(),match.end(),str(error))
    finish_polygon()
    return problems
