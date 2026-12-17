"""Local Aurora sector text editor. Python 3, standard library only."""
from pathlib import Path
from dataclasses import dataclass, field
import math
import re
import tkinter as tk
from tkinter import ttk, filedialog, messagebox, simpledialog
from coordinates import coordinate_pairs, parse_coordinate
from sector import discover_sector, sector_directories, read_sector_text
from diagnostics import check_syntax, Problem, SECTIONS as SYNTAX_SECTIONS
from i18n import Language, LocalizedStringVar
from format_hints import editing_hint

UI_BASE_SCALING = None

def configure_taskbar_identity():
    """Give Windows a separate application group instead of the Python icon."""
    try:
        import ctypes
        shell=ctypes.windll.shell32
        shell.SetCurrentProcessExplicitAppUserModelID.argtypes=(ctypes.c_wchar_p,)
        shell.SetCurrentProcessExplicitAppUserModelID.restype=ctypes.c_long
        shell.SetCurrentProcessExplicitAppUserModelID('TMP.SectorEditor')
    except (AttributeError,OSError):
        pass

COORD = re.compile(r'([NSEW])(\d{2,3})\.(\d{2})\.(\d{2})\.(\d{3})\b')
DISPLAY_MODES = {'Auto': 'auto', 'Points': 'points', 'Lines': 'lines', 'Polygon': 'polygon', 'No geometry': 'none'}
SECTOR_EXTENSIONS = ('.isc', '.apt', '.fix', '.ndb', '.vor', '.gts', '.txi', '.geo',
                     '.tfl', '.fir', '.artcc', '.hartcc', '.lartcc', '.airspace',
                     '.hairspace', '.lairspace', '.awh', '.awl', '.mva', '.sid',
                     '.str', '.vrt', '.vfi', '.hold', '.rw', '.elev', '.clr',
                     '.def', '.atc', '.atis', '.cpr', '.loa', '.sym', '.rwy',
                     '.txo', '.txc', '.stp', '.apr', '.pier', '.bld', '.danger',
                     '.restrict', '.prohibit')
# https://wiki.ivao.aero/en/home/devops/manuals/SectorFile_Definition
FILE_MODES = {
    **dict.fromkeys(('.geo', '.danger', '.restrict', '.restricted', '.prohibit', '.prohibited',
                     '.rwy', '.rw', '.txo', '.txc', '.stp', '.apr', '.pier', '.bld', '.fir',
                     '.artcc', '.hartcc', '.lartcc', '.airspace', '.hairspace', '.lairspace',
                     '.awh', '.awl', '.hairway', '.lairway', '.sid', '.str', '.vrt', '.hold', '.mva'), 'lines'),
    **dict.fromkeys(('.tfl', '.fcl'), 'polygon'),
    **dict.fromkeys(('.txi', '.gts', '.fix', '.ndb', '.vor', '.apt', '.ap', '.vfi', '.elev'), 'points'),
    **dict.fromkeys(('.clr', '.def', '.atc', '.atis', '.loa', '.cpr', '.sym'), 'none'),
}
POINT_FIELDS = {'.txi': 2, '.gts': 2, '.fix': 1, '.ndb': 2, '.vor': 2,
                '.apt': 3, '.ap': 3, '.vfi': 2, '.elev': 1}
GROUPED_TRACKS = {'.fir', '.artcc', '.hartcc', '.lartcc', '.airspace', '.hairspace',
                  '.lairspace', '.awh', '.awl', '.hairway', '.lairway', '.mva'}
NAMED_COLORS = dict(zip(
    ('black maroon green olive navy purple teal gray silver red lime yellow blue fuchsia aqua white '
     'moneygreen skyblue cream medgray').split(),
    ('000000 800000 008000 808000 000080 800080 008080 808080 c0c0c0 ff0000 00ff00 ffff00 '
     '0000ff ff00ff 00ffff ffffff c0dcc0 a6caf0 fffbf0 a4a0a0').split()))
COLOR_TOKEN = re.compile(r'(?<![\w])(?:cl[A-Za-z]+|\$[0-9a-f]{8}|\$[0-9a-f]{6}|\#[0-9a-f]{8}|\#[0-9a-f]{6}|\#[0-9a-f]{3}|0x[0-9a-f]{6}|%\d{1,3}:%?\d{1,3}:%?\d{1,3})(?![\w])', re.I)

def text_color(token):
    value = token.lower()
    if value.startswith('%'):
        rgb = [int(n.lstrip('%')) for n in value[1:].split(':')]
        return '#'+''.join(f'{n:02x}' for n in rgb) if all(0 <= n <= 255 for n in rgb) else None
    if value.startswith('#') and len(value) == 9:
        return '#'+value[-6:]
    if value.startswith('cl'):
        rgb = NAMED_COLORS.get(value[2:])
        return '#'+rgb if rgb else None
    if value.startswith('$'):
        # Aurora's opaque $FFRRGGBB colours use RGB; legacy $00BBGGRR
        # and six-digit Delphi TColor values use the reverse byte order.
        if len(value)==9 and value[1:3]=='ff':
            return '#'+value[-6:]
        # Delphi TColor stores its low three bytes in BBGGRR order.
        rgb = value[-6:]
        return '#'+rgb[4:6]+rgb[2:4]+rgb[0:2]
    if value.startswith('0x'):
        return '#'+value[2:]
    if len(value) == 4:
        return '#'+''.join(c*2 for c in value[1:])
    return value

def default_mode(path):
    return FILE_MODES.get(Path(path).suffix.lower(), 'auto') if path else 'auto'

SCHEME_ROLES={'.apt':'AIRPORT','.ap':'AIRPORT','.gts':'GATES','.txi':'TAXILABELS','.fix':'FIX',
              '.ndb':'NDB','.vor':'VOR','.vfi':'VFR','.elev':'ELEV_ALL','.rw':'RUNWAY',
              '.geo':'COAST','.rwy':'RUNWAY','.txo':'TAXIWAY','.txc':'TAXIWAYCENTER','.stp':'STOPBAR',
              '.apr':'APRON','.pier':'PIER','.bld':'BUILDING','.danger':'DANGER',
              '.restrict':'RESTRICTED','.restricted':'RESTRICTED','.prohibit':'PROHIBITED','.prohibited':'PROHIBITED',
              '.fir':'ARTCC','.artcc':'ARTCC','.airspace':'ARTCC','.hartcc':'ARTCCHIGH','.hairspace':'ARTCCHIGH',
              '.lartcc':'ARTCCLOW','.lairspace':'ARTCCLOW','.awh':'AIRWAYHIGH','.hairway':'AIRWAYHIGH',
              '.awl':'AIRWAYLOW','.lairway':'AIRWAYLOW','.sid':'SID','.str':'STAR','.vrt':'VFRROUTE',
              '.hold':'HOLDINGS','.mva':'MRVA'}
COLOUR_ALIASES={'TAXI_CENTER':'TAXIWAYCENTER','STOPLINE':'STOPBAR','PROHIBIT':'PROHIBITED',
                'RESTRICT':'RESTRICTED','PARKING':'GATES','APPRON':'APRON'}

def read_colour_scheme(path):
    result={}
    for line in read_sector_text(Path(path)).splitlines():
        if '=' not in line or line.lstrip().startswith(('//',';')):
            continue
        key,value=line.split('=',1)
        value=value.split('//',1)[0].strip()
        if COLOR_TOKEN.fullmatch(value):
            colour=text_color(value)
            if colour:result[key.strip().upper()]=colour
    for alias,key in COLOUR_ALIASES.items():
        if key in result:result[alias]=result[key]
    return result

def point_label(line, vertex):
    prefix = line[:vertex.start].strip().strip(';').strip()
    if prefix:
        return prefix.split(';', 1)[0].strip()
    return vertex.literal

def project_symbols(files):
    references, colors = {}, {}
    for path,text in files.items():
        if Path(path).suffix.lower() not in ('.def','.isc','.txt',*POINT_FIELDS):
            continue
        section = ''
        for number,line in enumerate(text.splitlines(),1):
            if line.strip().startswith('['):
                section = line.strip().split(']')[0][1:].upper()
                continue
            fields=line.split('//',1)[0].strip().split(';')
            if len(fields)<2 or line.strip().startswith(('//',';')):
                continue
            if Path(path).suffix.lower()=='.def' or section=='DEFINE':
                if COLOR_TOKEN.fullmatch(fields[1].strip()):
                    color=text_color(fields[1].strip())
                    if color:
                        colors[fields[0].upper()]=color
            offset = POINT_FIELDS.get(Path(path).suffix.lower())
            if section in ('FIXES','NDB','VOR','VFRFIX','AIRPORT','AIRPORTS'):
                offset={'FIXES':1,'NDB':2,'VOR':2,'VFRFIX':2,'AIRPORT':3,'AIRPORTS':3}[section]
            if offset is not None:
                points=field_vertices(line,number,offset)
            elif Path(path).suffix.lower()=='.txt' and re.fullmatch(r'[A-Za-z0-9_.-]+',fields[0]):
                points=vertices(line,number)
            else:
                points=[]
            if points:
                references[fields[0].upper()]=(points[0].x,points[0].y)
    return references,colors

def apply_dark_theme(root):
    root.ui_accent='#00D0FF'
    accent=root.ui_accent
    background, panel, text = '#161616', '#111111', '#d6d6d6'
    border, active, selected = '#2b2b2b', '#242424', accent
    root.configure(background=background)
    # Clam respects custom colours on Windows, unlike the native ttk theme.
    style = ttk.Style(root)
    style.theme_use('clam')
    style.configure('.', background=background, foreground=text, bordercolor=border,
                    lightcolor=border, darkcolor=border, troughcolor='#0d0d0d',
                    selectbackground=selected, selectforeground='#111111')
    style.configure('TButton', background=panel, foreground=text, padding=(8, 5),
                    focusthickness=0, focuscolor=accent, borderwidth=0, relief='flat')
    style.configure('TFrame', background=panel)
    style.configure('TLabel', background=panel, font=('Segoe UI', 10))
    style.map('TButton', background=[('pressed', selected), ('active', active)],
              foreground=[('disabled', '#808080')])
    # Rounded, stretchable button surfaces; transparent corners blend with panels.
    def button_surface(fill, outline):
        image = tk.PhotoImage(master=root, width=24, height=24)
        def inside(x, y, inset, radius):
            lo, hi = inset, 23-inset
            cx = min(max(x, lo+radius), hi-radius)
            cy = min(max(y, lo+radius), hi-radius)
            return lo <= x <= hi and lo <= y <= hi and (x-cx)**2+(y-cy)**2 <= radius**2
        for y in range(24):
            for x in range(24):
                if inside(x, y, 0, 6):
                    image.put(fill if inside(x, y, 1, 5) else outline, (x, y))
        return image
    root.button_surfaces = [button_surface('#1c1c1c', '#333333'),
                            button_surface('#282828', accent),
                            button_surface('#383838', accent),
                            button_surface('#1c1c1c', accent)]
    normal, hover, pressed, focus = root.button_surfaces
    style.element_create('RoundedButton.border', 'image', normal,
                         ('pressed', pressed), ('active', hover), ('focus', focus),
                         border=7, sticky='nsew')
    style.layout('TButton', [('RoundedButton.border', {'sticky': 'nsew', 'children': [
        ('Button.padding', {'sticky': 'nsew', 'children': [('Button.label', {'sticky': 'nsew'})]})]})])
    style.configure('TButton', padding=(6, 4), font=('Segoe UI', 9), anchor='center', width=0)
    style.configure('Treeview', background=panel, fieldbackground=panel, foreground=text,
                    rowheight=30, bordercolor=border)
    style.map('Treeview', background=[('selected', selected)], foreground=[('selected', '#111111')])
    style.configure('Treeview.Heading', background=active, foreground=text, padding=2)
    style.map('Treeview.Heading', background=[('active', selected)])
    style.configure('TCombobox', fieldbackground=panel, background=active,
                    foreground=text, arrowcolor=text, insertcolor=text)
    style.map('TCombobox', fieldbackground=[('readonly', panel)],
              foreground=[('disabled', '#808080'), ('readonly', text)],
              selectbackground=[('readonly', panel)], selectforeground=[('readonly', text)])
    style.configure('TEntry', fieldbackground=panel, foreground=text, insertcolor=text)
    for name in ('TEntry','TCombobox'):
        style.map(name,bordercolor=[('focus',accent)])
    style.map('TCheckbutton',indicatorbackground=[('selected',accent)],indicatorforeground=[('selected','#111111')])
    for name in ('Vertical.TScrollbar', 'Horizontal.TScrollbar'):
        style.configure(name, background=active, arrowcolor=text, bordercolor=background, arrowsize=16, width=16)
        style.map(name, background=[('active', selected), ('pressed', selected)])
    style.configure('TPanedwindow', background=background, sashwidth=7)
    style.configure('Treeview', indent=22)
    style.configure('TCombobox', arrowsize=16)
    style.configure('TRadiobutton', indicatorsize=16, indicatormargin=3)
    style.configure('TCheckbutton', indicatorsize=16, indicatormargin=3)
    for pattern, value in (('*Background', background), ('*Foreground', text),
                           ('*Entry.background', panel), ('*Entry.insertBackground', text),
                           ('*Listbox.background', panel), ('*Listbox.foreground', text),
                           ('*Listbox.selectBackground', selected), ('*Listbox.selectForeground', '#111111'),
                           ('*Button.background', panel), ('*Button.activeBackground', active),
                           ('*Button.activeForeground', text)):
        root.option_add(pattern, value)
    # Use a dark native title bar where the Windows DWM supports it.
    def dark_title_bar():
        try:
            import ctypes
            from ctypes import wintypes
            dwm = ctypes.windll.dwmapi
            dwm.DwmSetWindowAttribute.argtypes = (wintypes.HWND, wintypes.DWORD, ctypes.c_void_p, wintypes.DWORD)
            parent = ctypes.windll.user32.GetParent
            parent.argtypes = (wintypes.HWND,)
            parent.restype = wintypes.HWND
            hwnd = parent(root.winfo_id())
            enabled = ctypes.c_int(1)
            dwm.DwmSetWindowAttribute(hwnd, 20, ctypes.byref(enabled), ctypes.sizeof(enabled))
        except (AttributeError, OSError):
            pass
    root.after_idle(dark_title_bar)

@dataclass
class Vertex:
    x: float
    y: float
    line: int
    start: int
    end: int
    literal: str

@dataclass
class Shape:
    vertices: list = field(default_factory=list)
    polygon: bool = False
    fill: str = ''
    outline: str = ''
    width: float = 1
    filled: bool = True
    label: str = ''
    font_size: int = 10
    caption: str = ''
    role: str = ''
    fill_token: str = ''

def vertices(line, number):
    return [Vertex(lon, lat, number, start, end, line[start:end])
            for lon, lat, start, end in coordinate_pairs(line)]

def map_geometry(text, path=None, references=None, colors=None):
    """PLF blocks retain vertex locations; ordinary files keep per-line geometry."""
    shapes = []
    polygon_file = bool(path and Path(path).suffix.lower() in ('.plf', '.tfl', '.fcl'))
    polygon_section = False
    block = None
    for number, line in enumerate(text.splitlines(), 1):
        stripped = line.strip()
        if not stripped or stripped.startswith(('//', ';')):
            continue
        if stripped.startswith('['):
            block = None
            polygon_section = stripped.upper() in ('[FILLCOLOR]', '[POLYGONS]', '[POLYGON]', '[REGIONS]')
            continue
        points = vertices(line, number)
        line_file = bool(path and Path(path).suffix.lower() in ('.geo', '.rwy', '.txo', '.txc', '.stp', '.apr', '.pier', '.bld', '.danger', '.restrict', '.prohibit', '.restricted', '.prohibited'))
        if line_file:
            points = (field_vertices(line, number, 0, references) + field_vertices(line, number, 2, references)) or points
        elif references and not points:
            points = field_vertices(line, number, 0, references)
        fields = [part.strip() for part in line.split('//', 1)[0].split(';')]
        # FILLCOLOR: activation;fill;stroke width;stroke colour;opacity flag.
        header = len(fields) >= 4 and not points and (polygon_file or polygon_section or fields[0].upper() == 'STATIC')
        if header:
            polygon_section = True
            color = lambda value: (text_color(value.strip('<>')) or '') if COLOR_TOKEN.fullmatch(value.strip('<>')) else (colors or {}).get(value.strip('<>').upper(), '')
            try:
                width = max(0, min(10, float(fields[2])))
            except ValueError:
                width = 1
            block = Shape(polygon=True, outline=color(fields[3]), fill=color(fields[1]), width=width, fill_token=fields[1].upper())
            shapes.append(block)
        elif points:
            if block is not None:
                block.vertices.extend(points)
            else:
                outline=''
                if line_file and len(fields)>4:
                    token=fields[4].strip('<>')
                    outline=text_color(token) if COLOR_TOKEN.fullmatch(token) else (colors or {}).get(token.upper(),'')
                shapes.append(Shape(points,outline=outline))
    return [shape for shape in shapes if shape.vertices]

def coordinate(value):
    return parse_coordinate(value)[0]

def display_geometry(text, path, mode, references=None, colors=None):
    extension = Path(path).suffix.lower() if path else ''
    if extension in FILE_MODES:
        mode = FILE_MODES[extension]
    if mode == 'none':
        return []
    if extension in GROUPED_TRACKS:
        return fir_geometry(text, 'lines', references)
    if extension in POINT_FIELDS:
        return point_geometry(text, POINT_FIELDS[extension], references)
    if extension == '.rw':
        return [Shape(points) for number,line in enumerate(text.splitlines(),1)
                if not line.strip().startswith(('//',';','['))
                and len(points := field_vertices(line,number,7,references)+field_vertices(line,number,9,references)) == 2]
    if extension in ('.sid', '.str', '.vrt', '.hold'):
        return route_geometry(text, extension, references)
    if extension == '.isc':
        result, section, block, start = [], '', [], 1
        section_types = {'AIRPORT': '.apt', 'AIRPORTS': '.apt', 'ELEVATION': '.elev', 'RUNWAY': '.rw',
                         'FIXES': '.fix', 'NDB': '.ndb', 'VOR': '.vor', 'GATES': '.gts', 'TAXIWAY': '.txi',
                         'HIGH AIRWAY': '.awh', 'LOW AIRWAY': '.awl', 'VFRFIX': '.vfi', 'VFRENR': '.vfi',
                         'VFRROUTE': '.vrt', 'VFRRTEENR': '.vrt', 'SID': '.sid', 'STAR': '.str',
                         'HOLDENR': '.hold', 'ARTCC': '.artcc', 'AIRSPACE': '.airspace',
                         'ARTCC HIGH': '.hartcc', 'AIRSPACE HIGH': '.hairspace',
                         'ARTCC LOW': '.lartcc', 'AIRSPACE LOW': '.lairspace', 'MVA': '.fir',
                         'GEO': '.geo', 'FILLCOLOR': '.tfl'}
        def flush():
            if section in section_types:
                for shape in display_geometry('\n'.join(block), 'inline'+section_types[section], 'auto', references, colors):
                    shape.role=section_types[section]
                    for vertex in shape.vertices:
                        vertex.line += start-1
                    result.append(shape)
        for number,line in enumerate(text.splitlines(),1):
            if line.strip().startswith('['):
                flush()
                section=line.strip().split(']')[0][1:].upper()
                block=[]
                start=number+1
            else:
                block.append(line)
        flush()
        return result
    shapes = map_geometry(text, path, references, colors)
    if mode == 'auto':
        mode = default_mode(path)
    if mode == 'auto':
        return shapes
    if mode == 'points':
        return [Shape([v]) for shape in shapes for v in shape.vertices]
    result = []
    pending = None
    lines = text.splitlines()
    for shape in shapes:
        if shape.polygon:
            pending = None
            if mode == 'lines':
                line_groups = {}
                for vertex in shape.vertices:
                    line_groups.setdefault(vertex.line, []).append(vertex)
                chain = None
                for points in line_groups.values():
                    if len(points) > 1:
                        chain = None
                        result.append(Shape(points, outline=shape.outline, width=shape.width))
                    else:
                        if chain is None:
                            chain = Shape(outline=shape.outline, width=shape.width)
                            result.append(chain)
                        chain.vertices.extend(points)
                continue
            result.append(Shape(shape.vertices, polygon=mode == 'polygon',
                                fill=shape.fill, outline=shape.outline, width=shape.width,
                                fill_token=shape.fill_token,filled=shape.filled))
            continue
        # GEO rows with several coordinate pairs remain independent segments.
        if mode == 'lines' and len(shape.vertices) > 1:
            pending = None
            result.append(shape)
            continue
        first = shape.vertices[0].line
        if pending is not None:
            between = lines[pending.vertices[-1].line:first-1]
            if any(not line.strip() or (extension in ('.geo', '.txo', '.txc', '.stp', '.apr', '.pier', '.bld', '.rwy') and line.strip().startswith('//')) or (line.strip() and not line.strip().startswith(('//', ';')))
                   for line in between):
                pending = None
        if pending is None:
            pending = Shape(polygon=mode == 'polygon')
            result.append(pending)
        pending.vertices.extend(shape.vertices)
    return result

def field_vertices(line, number, offset, references=None):
    fields = list(re.finditer(r'([^;]*)(?:;|$)', line.split('//', 1)[0]))
    if len(fields) <= offset+1:
        return []
    a, b = fields[offset:offset+2]
    try:
        def component(value, axis):
            ref=(references or {}).get(value.strip().upper())
            return (ref[axis], None) if ref else parse_coordinate(value)
        lat, lat_axis = component(a[1], 1)
        lon, lon_axis = component(b[1], 0)
        if abs(lat) > 90 or abs(lon) > 180 or lat_axis == 'lon' or lon_axis == 'lat':
            return []
    except ValueError:
        return []
    start = a.start(1)+len(a[1])-len(a[1].lstrip())
    end = b.end(1)-len(b[1])+len(b[1].rstrip())
    return [Vertex(lon, lat, number, start, end, line[start:end])]

def point_geometry(text, offset, references=None):
    shapes=[]
    for number,line in enumerate(text.splitlines(),1):
        if line.strip().startswith(('//',';','[')):
            continue
        points=field_vertices(line,number,offset,references)
        if points:
            caption=''
            if offset==3:
                fields=line.split(';')
                name=fields[5].strip() if len(fields)>5 else ''
                caption=fields[0].strip()+(' — '+name if name else '')
            shapes.append(Shape(points,caption=caption))
    return shapes

def route_geometry(text, extension, references=None):
    shapes, block, previous = [], None, None
    for number,line in enumerate(text.splitlines(),1):
        stripped=line.strip()
        if not stripped or stripped.startswith(('//', ';', '[')):
            continue
        fields=stripped.split(';')
        if extension in ('.sid', '.str'):
            if len(fields)>4 and re.fullmatch(r'[A-Za-z]{4}', fields[0]) and re.fullmatch(r'[\dLRC:]+', fields[1], re.I):
                block=None
                continue
            offset, group=0,''
        elif extension == '.vrt':
            offset=2 if fields[0] and not fields[0].isdigit() else 1
            group=tuple(fields[:offset])
        else:
            offset, group=1,fields[0]
        if '<br>' in stripped.lower():
            block=None
        points=field_vertices(line,number,offset,references)
        if not points:
            block=None
            continue
        if block is None or group != previous:
            block=Shape()
            shapes.append(block)
        block.vertices.extend(points)
        previous=group
    return shapes

def fir_geometry(text, mode, references=None):
    if mode == 'auto':
        mode = 'lines'
    shapes = []
    block = None
    previous_name = None
    for number, line in enumerate(text.splitlines(), 1):
        stripped = line.strip()
        if not stripped or stripped.startswith(('//', ';')):
            continue
        fields = stripped.split(';')
        if len(fields)>=2 and fields[0].upper()=='L':
            points=field_vertices(line,number,2,references)
            if points:
                label=fields[1].strip()
                font_size=10
                if len(fields)>4 and fields[4].strip():
                    try:
                        font_size=max(7,min(48,int(fields[4])))
                    except ValueError:
                        label=fields[4].strip()
                        if len(fields)>5:
                            try:font_size=max(7,min(48,int(fields[5])))
                            except ValueError:pass
                shapes.append(Shape(points,label=label,font_size=font_size))
            block=None
            previous_name=fields[1].strip()
            continue
        if len(fields) < 2 or fields[0].upper() != 'T':
            block = None
            previous_name = None
            continue
        points = field_vertices(line, number, 2, references)
        name = fields[1].strip()
        if not points:
            points = field_vertices(line, number, 1, references)
            name = previous_name or ''
        if not points:
            block = None
            previous_name = None
            continue
        if mode == 'points':
            shapes.extend(Shape([v]) for v in points)
            continue
        if block is None or name != previous_name:
            block = Shape(polygon=mode == 'polygon')
            shapes.append(block)
        block.vertices.extend(points)
        previous_name = name
    return shapes

class Editor:
    def __init__(self, root, settings_path=None):
        self.language = Language(settings_path)
        self.tr = self.language.translate
        self.root = root
        # Scale point-based fonts and native dialogs relative to the current DPI.
        self.ui_scale=1.125
        root.tk.call('tk', 'scaling', float(root.tk.call('tk', 'scaling')) * self.ui_scale)
        apply_dark_theme(root)
        self.path = None
        self.folder = None
        self.sector_path = None
        self.project_files = set()
        self.project_directories = []
        self.references = {}
        self.defined_colors = {}
        self.scheme_path=Path(r'C:\Aurora\ColorSchemes\LEVLOGVINOV.clr')
        self.default_scheme_path=self.scheme_path
        try:self.scheme_colors=read_colour_scheme(self.scheme_path)
        except (OSError,ValueError):self.scheme_colors={}
        self.default_scheme_colors = dict(self.scheme_colors)
        self.project_texts = {}
        self.encoding = 'utf-8'
        self.newline = '\r\n'
        self.original = ''
        self.disk = None
        self.timer = None
        self.autosave_timer = None
        self.layers = {}
        self.map_sources = {}
        self.point_sources = {}
        self.display_modes = {}
        self.map_view = None
        self.geometry_cache = {}
        self.render_timer = None
        self.marker_timer = None
        self.last_map_scene = None
        self.point_sprites = {}
        self.zoom_timer = None
        self.zoom_base = None
        self.color_tags = set()
        self.problems = {}
        self.problem_scope = 'file'
        self.problem_path = None
        self.syntax_cache = {}
        self.last_large_refresh = None
        self.syntax_timer = None
        self.problem_window = None
        self.syntax_tooltip = None
        self.tooltip_timer = None
        self.hover_problem = None
        self.control_held = False
        root.title('Aurora Sector Editor')
        icon_path=Path(__file__).resolve().parent/'assets'/'tmp_icon.ico'
        self.brand_icon=None
        self.window_icons=[]
        if icon_path.is_file():
            try:
                root.iconbitmap(default=str(icon_path))
            except tk.TclError:
                pass
            try:
                from PIL import Image, ImageTk
                with Image.open(icon_path) as icon:
                    source=icon.convert('RGBA')
                    self.brand_icon=ImageTk.PhotoImage(source.resize((28,28),Image.Resampling.LANCZOS),master=root)
                    self.window_icons=[ImageTk.PhotoImage(source.resize((size,size),Image.Resampling.LANCZOS),master=root)
                                       for size in (16,32,48,256)]
                root.iconphoto(True,*self.window_icons)
            except (ImportError,OSError,tk.TclError):
                pass
        root.geometry('1400x860')
        self.window_title = LocalizedStringVar(self.language, value='Aurora Sector Editor')
        header = tk.Frame(root, background='#151515', height=38)
        header.pack(fill='x')
        self.language_choice=tk.StringVar(value='English' if self.language.code=='en' else 'Русский')
        language_box=ttk.Combobox(header,textvariable=self.language_choice,values=('English','Русский'),state='readonly',width=9)
        language_box.pack(side='left',padx=8,pady=5)
        language_box.bind('<<ComboboxSelected>>',self.change_language)
        tk.Label(header, image=self.brand_icon, text='' if self.brand_icon else self.tr('ASE'), background='#151515', foreground='white',
                 font=('Segoe UI', 9, 'bold'), padx=6, pady=4).pack(side='left', padx=(12, 4))
        title = tk.Label(header, textvariable=self.window_title, background='#151515',
                         foreground='#e0e0e0', font=('Segoe UI', 10, 'bold'), padx=12, pady=9, anchor='w')
        title.pack(side='left', fill='x', expand=True)
        self.autosave_enabled=tk.BooleanVar(value=True)
        self.autosave_controls=ttk.Frame(header)
        self.autosave_controls.pack(side='left',padx=6,pady=5)
        ttk.Checkbutton(self.autosave_controls,text=self.tr('Autosave'),variable=self.autosave_enabled,
                        command=self.toggle_autosave).pack(side='left')
        self.header_save_button=ttk.Button(self.autosave_controls,text=self.tr('Save'),command=self.save)
        for label, action in [('✕', self.close), ('□', self.toggle_maximize), ('—', lambda: root.iconify())]:
            button = tk.Button(header, text=self.tr(label), command=action, background='#151515', foreground='#e0e0e0',
                               activebackground='#303030', activeforeground='white', borderwidth=0,
                               highlightthickness=0, width=5, font=('Segoe UI', 11), takefocus=False)
            button.pack(side='right', fill='y')
            hover = '#a83232' if label == '✕' else '#292929'
            button.bind('<Enter>', lambda e, color=hover: e.widget.configure(background=color))
            button.bind('<Leave>', lambda e: e.widget.configure(background='#151515'))
        for widget in (header, title):
            widget.bind('<Double-1>', lambda e: self.toggle_maximize())
            widget.bind('<ButtonPress-1>', self.drag_window)
        root.after_idle(self.configure_window)
        root.bind('<Map>', lambda e: root.after_idle(self.hide_system_header) if e.widget == root else None, add='+')
        root.bind('<Map>',lambda e:self.theme_dialog(e.widget)
                  if isinstance(e.widget,tk.Toplevel) and not e.widget.overrideredirect() else None,add='+')
        workspace = tk.Frame(root, background='#161616')
        workspace.pack(fill='both', expand=True)
        panes = ttk.Panedwindow(workspace, orient='horizontal')
        self.workspace_panes=panes
        self.workspace_layout=tk.StringVar(value='both')
        self.workspace_layout_text=LocalizedStringVar(self.language,value='Text and map')
        self.show_file_structure=tk.BooleanVar(value=True)
        self.show_text_panel=tk.BooleanVar(value=True)
        self.show_map_panel=tk.BooleanVar(value=True)
        self.panel_buttons={};self.panel_icons=[]
        style=ttk.Style(root)
        style.configure('Panel.Toolbutton',padding=5,relief='flat',borderwidth=0)
        style.map('Panel.Toolbutton',background=[('selected','#124553'),('active','#282828')])
        for name,variable,lines in [
                ('files',self.show_file_structure,[[(5,2),(15,2),(20,7),(20,22),(5,22),(5,2)],[(15,2),(15,7),(20,7)]]),
                ('text',self.show_text_panel,[[(3,4),(21,4)],[(12,4),(12,21)],[(8,21),(16,21)]]),
                ('map',self.show_map_panel,[[(2,5),(8,2),(16,5),(22,2),(22,19),(16,22),(8,19),(2,22),(2,5)],[(8,2),(8,19)],[(16,5),(16,22)]])]:
            icon=tk.PhotoImage(master=root,width=24,height=24)
            for line in lines:
                for (x,y),(bx,by) in zip(line,line[1:]):
                    steps=max(abs(bx-x),abs(by-y),1)
                    for i in range(steps+1):
                        px,py=round(x+(bx-x)*i/steps),round(y+(by-y)*i/steps)
                        icon.put('#eeeeee',to=(px,py,min(24,px+2),min(24,py+2)))
            self.panel_icons.append(icon)
            button=ttk.Checkbutton(header,image=icon,variable=variable,style='Panel.Toolbutton',
                                   command=self.toggle_workspace_panels,takefocus=True)
            button.pack(side='left',padx=2,pady=5)
            self.panel_buttons[name]=button
        panes.pack(fill='both', expand=True, padx=6, pady=4)
        left = ttk.Frame(panes)
        self.file_structure_pane=left
        panes.add(left, weight=1)
        left.columnconfigure(0, weight=1)
        left.rowconfigure(2, weight=1)
        file_toolbar = ttk.Frame(left, padding=(8, 8, 8, 0))
        file_toolbar.grid(row=0, column=0, sticky='ew')
        file_actions = [('Open full sector', self.open_sector), ('Open single file', self.open_dialog)]
        for index, (label, command) in enumerate(file_actions):
            ttk.Button(file_toolbar, text=self.tr(label), command=command).grid(
                row=index // 2, column=index % 2, sticky='ew', padx=(0, 4) if index % 2 == 0 else (4, 0))
        file_toolbar.columnconfigure(0, weight=1, uniform='file_actions')
        file_toolbar.columnconfigure(1, weight=1, uniform='file_actions')
        creation = ttk.Frame(left)
        creation.grid(row=1, column=0, sticky='ew', padx=8, pady=8)
        ttk.Button(creation, text=self.tr('Create file'), command=self.create_file).grid(row=0, column=0, sticky='ew', padx=(0, 4))
        ttk.Button(creation, text=self.tr('Create folder'), command=self.create_folder).grid(row=0, column=1, sticky='ew', padx=(4, 0))
        creation.columnconfigure(0, weight=1, uniform='creation_actions')
        creation.columnconfigure(1, weight=1, uniform='creation_actions')
        self.structure_panes=ttk.Panedwindow(left,orient='vertical')
        self.structure_panes.grid(row=2,column=0,sticky='nsew',padx=8,pady=(0,8))
        file_structure=ttk.Frame(self.structure_panes)
        layer_structure=ttk.Frame(self.structure_panes)
        self.structure_panes.add(file_structure,weight=1)
        self.structure_panes.add(layer_structure,weight=1)
        self.tree = ttk.Treeview(file_structure, show='tree', height=5, selectmode='extended')
        self.tree.pack(fill='both',expand=True)
        self.tree.bind('<Double-1>', self.select_file)
        self.tree.bind('<Button-3>', self.file_context_menu)
        self.error_icon = tk.PhotoImage(master=root, width=14, height=16)
        self.error_icon.put('#ff6666', to=(5, 2, 9, 10))
        self.error_icon.put('#ff6666', to=(5, 12, 9, 15))
        self.error_icon = self.error_icon.subsample(2, 2)
        self.warning_icon=tk.PhotoImage(master=root,width=7,height=8)
        self.warning_icon.put('#ffd34d',to=(2,1,4,5))
        self.warning_icon.put('#ffd34d',to=(2,6,4,8))
        self.layer_list = ttk.Treeview(layer_structure, columns=('visible', 'mode'), show='tree headings', height=5, selectmode='extended')
        self.layer_list.heading('#0', text=self.tr('File'))
        self.layer_list.heading('visible', text=self.tr('Visible'))
        self.layer_list.column('visible', width=55, stretch=False)
        self.layer_list.heading('mode', text=self.tr('Display'))
        self.layer_list.column('mode', width=85, stretch=False)
        self.layer_list.pack(fill='both',expand=True)
        self.layer_list.bind('<Double-1>', self.open_layer)
        self.layer_list.bind('<Button-3>', self.layer_context_menu)
        self.layer_list.bind('<<TreeviewSelect>>', self.sync_display_mode)
        self.mode_target = LocalizedStringVar(self.language, value='Current file display')
        self.mode_choice = tk.StringVar(value=self.tr('Auto'))
        mode_box = ttk.Combobox(left, textvariable=self.mode_choice, values=[self.tr(label) for label in DISPLAY_MODES], state='readonly')
        self.mode_box = mode_box
        mode_box.bind('<<ComboboxSelected>>', self.set_display_mode)
        center = ttk.Frame(panes)
        self.editor_pane=center
        panes.add(center, weight=4)
        editor_toolbar = ttk.Frame(center, padding=5)
        editor_toolbar.pack(fill='x')
        search_button=ttk.Menubutton(editor_toolbar,text=self.tr('Search'))
        search_menu=self.context_menu()
        search_menu.add_command(label=self.tr('Find'),accelerator='Ctrl+F',command=self.find)
        search_menu.add_command(label=self.tr('Find and replace'),accelerator='Ctrl+H',command=self.find_replace)
        search_menu.add_command(label=self.tr('Find and replace in selection'),command=lambda:self.find_replace(True))
        search_button.configure(menu=search_menu)
        search_button.pack(side='left',padx=3)
        ttk.Button(editor_toolbar,text=self.tr('Coordinate converter'),command=self.show_coordinate_converter).pack(side='left',padx=3)
        format_converter=ttk.Menubutton(editor_toolbar,text='TFL ↔ GEO')
        format_menu=self.context_menu()
        format_menu.add_command(label='GEO → TFL',command=lambda:self.show_coordinate_converter(True))
        format_menu.add_command(label='TFL → GEO',command=lambda:self.show_coordinate_converter('tfl'))
        format_converter.configure(menu=format_menu)
        format_converter.pack(side='left',padx=3)
        self.problem_count = LocalizedStringVar(self.language, value='Problems: 0')
        self.format_warning_text=LocalizedStringVar(self.language,value='')
        self.format_warning_label=ttk.Label(center,textvariable=self.format_warning_text,
                                            image=self.warning_icon,compound='left',foreground='#ffd34d',padding=5)
        self.airport_hint_text=LocalizedStringVar(self.language, )
        self.airport_popup=None
        self.airport_hint_dismissed=None
        text_area = ttk.Frame(center)
        text_area.pack(fill='both', expand=True)
        self.gutter = tk.Canvas(text_area, width=54, background='#111111', highlightthickness=0)
        self.gutter.pack(side='left', fill='y')
        self.text = tk.Text(text_area, undo=True, wrap='none', background='#111111', foreground='#d6d6d6', insertbackground='white', selectbackground='#383838', selectforeground='white', highlightthickness=0, borderwidth=0, font=('Consolas', 11), padx=10, pady=12)
        scroll = ttk.Scrollbar(text_area, command=self.text.yview)
        scroll.pack(side='right', fill='y')
        def text_scrolled(first, last):
            scroll.set(first, last)
            self.draw_line_numbers()
            if self.path and self.path.suffix.lower()=='.geo' and len(self.original)>150000:
                if self.timer:self.root.after_cancel(self.timer)
                self.timer=self.root.after(100,self.refresh)
        self.text.configure(yscrollcommand=text_scrolled)
        self.text.bind('<Configure>', lambda e: self.draw_line_numbers())
        horizontal = ttk.Scrollbar(text_area, orient='horizontal', command=self.text.xview)
        horizontal.pack(side='bottom', fill='x')
        self.text.configure(xscrollcommand=horizontal.set)
        self.text.pack(fill='both', expand=True)
        self.text.tag_configure('section', foreground='#c99570')
        self.text.tag_configure('coordinate', foreground='#79c9ba')
        self.text.tag_configure('syntax_text', foreground='#c8b6dc')
        self.text.tag_configure('syntax_number', foreground='#a9bfe5')
        self.text.tag_configure('syntax_identifier', foreground='#d9b477')
        self.text.tag_configure('syntax_keyword', foreground='#ce9178')
        self.text.tag_configure('syntax_file', foreground='#91b4db', underline=True)
        self.text.tag_configure('syntax_separator', foreground='#777777')
        self.text.tag_configure('comment', foreground='#858585')
        self.text.tag_configure('selected', background='#383838')
        self.text.tag_configure('syntax_error', foreground='#ff7878', background='#442424', underline=True)
        self.text.bind('<<Modified>>', self.changed)
        self.text.bind('<Motion>', self.syntax_hint)
        self.text.bind('<Leave>', lambda e:self.hide_syntax_tooltip())
        self.text.bind('<ButtonPress-1>', lambda e:self.hide_editor_popups(), add='+')
        self.text.bind('<B1-Motion>', lambda e:self.hide_editor_popups(), add='+')
        self.text.bind('<MouseWheel>', lambda e:self.hide_syntax_tooltip(), add='+')
        self.text.bind('<KeyRelease>', self.update_airport_hint, add='+')
        self.text.bind('<ButtonRelease-1>', self.update_airport_hint, add='+')
        self.text.bind('<Control-Button-1>',self.follow_text_link)
        self.text.bind('<Leave>',lambda e:self.clear_link_hover(),add='+')
        for key in ('Control_L','Control_R'):
            root.bind(f'<KeyPress-{key}>',lambda e:self.control_changed(True),add='+')
            root.bind(f'<KeyRelease-{key}>',lambda e:self.control_changed(False),add='+')
        root.bind('<FocusOut>',lambda e:self.control_changed(False) if e.widget==root else None,add='+')
        self.text.tag_configure('link_hover',foreground='#ffffff',background='#282828',underline=True)
        self.text.bind('<Escape>',lambda e:self.dismiss_airport_hint())
        self.text.tag_configure('airport_id',foreground='#d9a478')
        self.text.tag_configure('airport_number',foreground='#b3c4d0')
        self.text.tag_configure('airport_name',foreground='#a4bc92')
        self.text.tag_configure('airport_separator',foreground='#777777')
        self.text_area=text_area
        right = ttk.Frame(panes)
        self.map_pane=right
        panes.add(right, weight=3)
        map_toolbar = ttk.Frame(right, padding=5)
        map_toolbar.pack(fill='x')
        self.map_edit=None
        self.map_mode=tk.StringVar(value='view')
        ttk.Label(map_toolbar,text=self.tr('View')).pack(side='left',padx=(3,5))
        self.mode_switch_images=[]
        for enabled in (False,True):
            image=tk.PhotoImage(master=root,width=36,height=20)
            for y in range(20):
                for x in range(36):
                    nearest_x=min(26,max(9,x))
                    if (x-nearest_x)**2+(y-9.5)**2<=90:
                        image.put(root.ui_accent if enabled else '#303030',(x,y))
                    center_x=26 if enabled else 9
                    if (x-center_x)**2+(y-9.5)**2<=49:
                        image.put('#eeeeee',(x,y))
            self.mode_switch_images.append(image)
        ttk.Style(root).configure('Mode.Toolbutton',padding=2,relief='flat',borderwidth=0)
        self.mode_switch=ttk.Checkbutton(map_toolbar,style='Mode.Toolbutton',variable=self.map_mode,
                        onvalue='edit',offvalue='view',command=self.change_map_mode,takefocus=True,
                        image=(self.mode_switch_images[0],'selected',self.mode_switch_images[1]))
        self.mode_switch.pack(side='left',padx=2)
        ttk.Label(map_toolbar,text=self.tr('Edit')).pack(side='left',padx=(5,8))
        self.show_vertices=tk.BooleanVar(value=False)
        self.satellite_contrast=tk.DoubleVar(value=1.0)
        self.show_satellite=tk.BooleanVar(value=True)
        self.map_settings_window=None
        self.map_settings_icon=tk.PhotoImage(master=root,width=24,height=24)
        for y in range(24):
            for x in range(24):
                dx,dy=x-11.5,y-11.5
                radius=math.hypot(dx,dy)
                angle=math.atan2(dy,dx)
                # Eight square teeth around a solid ring and an open centre.
                tooth=abs((angle+math.pi/8)%(math.pi/4)-math.pi/8)<0.16
                if 4.5<=radius<=8 or (tooth and 7<=radius<=10.5):
                    self.map_settings_icon.put('#e8e8e8',(x,y))
        self.map_settings_button=ttk.Button(map_toolbar,image=self.map_settings_icon,
                                          command=self.show_map_settings)
        self.map_settings_button.pack(side='right',padx=3)
        ttk.Button(right, text=self.tr('Fit map'), command=self.fit_map).pack(fill='x', padx=8, pady=4)
        self.canvas = tk.Canvas(right, background='#171717', highlightthickness=0, confine=False)
        if 'RADARBACK' in self.scheme_colors:
            self.canvas.configure(background=self.scheme_colors['RADARBACK'])
        self.canvas.pack(fill='both', expand=True)
        self.map_parent=right
        self.canvas.bind('<Configure>', lambda e: self.request_render())
        self.canvas.bind('<MouseWheel>', self.zoom)
        self.canvas.bind('<ButtonPress-1>', self.map_press)
        self.canvas.bind('<ButtonRelease-1>', self.map_release)
        self.canvas.bind('<B1-Motion>', lambda e: self.canvas.scan_dragto(e.x, e.y, gain=1))
        self.canvas.bind('<Double-1>', self.select_geometry)
        self.canvas.bind('<Button-3>', self.map_context_menu)
        self.status = LocalizedStringVar(self.language, value='Open a sector or file to begin.')
        footer=ttk.Frame(root)
        footer.pack(fill='x')
        self.save_status=LocalizedStringVar(self.language,value='')
        ttk.Label(footer,textvariable=self.save_status,padding=8).pack(side='right')
        ttk.Label(footer, textvariable=self.status, padding=8).pack(side='left',fill='x',expand=True)
        for key, action in [('<Control-o>', self.open_dialog), ('<Control-s>', self.save), ('<Control-Shift-S>', self.save_as), ('<Control-f>', self.find), ('<Control-n>', self.new)]:
            root.bind(key, lambda e, f=action: f())
        for widget in (self.tree, self.layer_list, self.text):
            widget.bind('<Control-KeyPress>', self.edit_shortcut, add='+')
        self.text.bind('<Shift-KeyPress>', self.shift_text_input, add='+')
        self.text.bind('<KeyPress>', self.filter_text_input, add='+')
        self.text.bind('<<Paste>>', self.paste_ascii, add='+')
        root.protocol('WM_DELETE_WINDOW', self.close)
        self.compact_widgets(root)
        self.localized_widgets={}
        self.capture_ui_text()

    def create_dialog(self):
        window=tk.Toplevel(self.root)
        self.theme_dialog(window)
        return window

    def theme_dialog(self,window):
        if getattr(window,'dark_header',None) is not None or window.overrideredirect():return
        window.configure(highlightthickness=1,highlightbackground='#555555',highlightcolor='#555555')
        header=tk.Frame(window,background='#151515',height=34)
        window.dark_header=header
        children=[w for w in window.winfo_children() if w is not header and w.winfo_manager()=='pack']
        header.pack(side='top',fill='x',**({'before':children[0]} if children else {}))
        title=LocalizedStringVar(self.language,value=window.title())
        original_title=window.title
        def set_title(value=None):
            if value is None:return original_title()
            title.set(self.language.english(value));return original_title(value)
        window.title=set_title
        label=tk.Label(header,textvariable=title,background='#151515',foreground='#eeeeee',
                       font=('Segoe UI',10,'bold'),padx=10,pady=7,anchor='w')
        label.pack(side='left',fill='x',expand=True)
        def close():
            command=window.protocol('WM_DELETE_WINDOW')
            if command:window.tk.call(command)
            else:window.destroy()
        tk.Button(header,text='×',command=close,background='#151515',foreground='#eeeeee',
                  activebackground='#a83232',activeforeground='white',borderwidth=0,
                  font=('Segoe UI',14),padx=10,takefocus=True).pack(side='right',fill='y')
        def start(event):window.header_drag=(event.x_root-window.winfo_x(),event.y_root-window.winfo_y())
        def move(event):
            dx,dy=window.header_drag
            window.geometry(f'+{event.x_root-dx}+{event.y_root-dy}')
        for widget in (header,label):
            widget.bind('<ButtonPress-1>',start);widget.bind('<B1-Motion>',move)
        def remove_caption(event=None):
            if event is not None and event.widget is not window:return
            try:
                import ctypes
                from ctypes import wintypes
                user=ctypes.windll.user32
                user.GetParent.argtypes=(wintypes.HWND,);user.GetParent.restype=wintypes.HWND
                hwnd=user.GetParent(window.winfo_id())
                user.GetWindowLongW.argtypes=(wintypes.HWND,ctypes.c_int);user.GetWindowLongW.restype=wintypes.LONG
                user.SetWindowLongW.argtypes=(wintypes.HWND,ctypes.c_int,wintypes.LONG)
                user.SetWindowPos.argtypes=(wintypes.HWND,wintypes.HWND,ctypes.c_int,ctypes.c_int,ctypes.c_int,ctypes.c_int,wintypes.UINT)
                user.SetWindowLongW(hwnd,-16,user.GetWindowLongW(hwnd,-16)&~0x00C00000)
                user.SetWindowPos(hwnd,None,0,0,0,0,0x0027)
            except (AttributeError,OSError,tk.TclError):pass
        window.bind('<Map>',remove_caption,add='+')
        window.after_idle(remove_caption)

    def change_workspace_layout(self):
        panes=self.workspace_panes
        visible=panes.panes()
        editor=str(self.editor_pane);map_pane=str(self.map_pane)
        if editor in visible and map_pane in visible:
            self.workspace_sashes=[panes.sashpos(i) for i in range(len(visible)-1)]
        mode=self.workspace_layout.get()
        self.show_text_panel.set(mode!='map')
        self.show_map_panel.set(mode!='text')
        self.workspace_layout_text.set({'both':'Text and map','text':'Text editor only','map':'Map only'}[mode])
        if mode=='map':
            if editor in visible:panes.forget(self.editor_pane)
        elif editor not in visible:panes.insert(1 if self.show_file_structure.get() else 0,self.editor_pane,weight=4)
        visible=panes.panes()
        if mode=='text':
            if map_pane in visible:panes.forget(self.map_pane)
        elif map_pane not in visible:panes.add(self.map_pane,weight=3)
        if mode=='both' and hasattr(self,'workspace_sashes'):
            def restore():
                if self.workspace_layout.get()=='both':
                    for i,position in enumerate(self.workspace_sashes[:len(panes.panes())-1]):panes.sashpos(i,position)
            self.root.after_idle(restore)
        if mode=='text':self.text.focus_set()
        else:
            target=self.map_edit.canvas if self.map_edit and self.map_edit.active else self.canvas
            target.focus_set()
            self.root.after_idle(self.render)

    def toggle_workspace_panels(self):
        panes=self.workspace_panes
        desired=[(self.file_structure_pane,self.show_file_structure.get(),1),
                 (self.editor_pane,self.show_text_panel.get(),4),
                 (self.map_pane,self.show_map_panel.get(),3)]
        for pane,enabled,weight in desired:
            if not enabled and str(pane) in panes.panes():panes.forget(pane)
        index=0
        for pane,enabled,weight in desired:
            if enabled:
                if str(pane) not in panes.panes():panes.insert(index,pane,weight=weight)
                index+=1
        text,map_visible=self.show_text_panel.get(),self.show_map_panel.get()
        self.workspace_layout.set('both' if text and map_visible else 'text' if text else 'map' if map_visible else 'none')
        if hasattr(self,'workspace_sashes'):del self.workspace_sashes
        if map_visible:self.root.after_idle(self.render)
        elif text:self.text.focus_set()

    def toggle_file_structure(self):
        panes=self.workspace_panes
        visible=str(self.file_structure_pane) in panes.panes()
        if self.show_file_structure.get() and not visible:
            panes.insert(0,self.file_structure_pane,weight=1)
            if hasattr(self,'file_structure_width'):
                self.root.after_idle(lambda:panes.sashpos(0,self.file_structure_width)
                                     if self.show_file_structure.get() else None)
        elif not self.show_file_structure.get() and visible:
            self.file_structure_width=panes.sashpos(0)
            panes.forget(self.file_structure_pane)
        if hasattr(self,'workspace_sashes'):del self.workspace_sashes
        self.root.after_idle(self.render)

    def show_map_settings(self):
        if self.map_settings_window is not None and self.map_settings_window.winfo_exists():
            self.map_settings_window.lift()
            return
        window=self.create_dialog()
        self.map_settings_window=window
        window.title(self.tr('Map settings'))
        window.transient(self.root)
        window.resizable(False,False)
        panel=ttk.Frame(window,padding=12)
        panel.pack(fill='both',expand=True)
        self.vertices_toggle=ttk.Checkbutton(panel,text=self.tr('Show vertices'),variable=self.show_vertices,
                                           command=self.render)
        self.vertices_toggle.pack(anchor='w',pady=(0,8))
        ttk.Button(panel,text=self.tr('Restore default colour scheme'),command=self.restore_default_scheme).pack(fill='x')
        ttk.Separator(panel).pack(fill='x',pady=12)
        ttk.Checkbutton(panel,text=self.tr('Satellite imagery'),variable=self.show_satellite,
                        command=self.render).pack(anchor='w',pady=(0,8))
        ttk.Label(panel,text=self.tr('Satellite contrast')).pack(anchor='w')
        value_label=ttk.Label(panel)
        value_label.pack(anchor='w')
        def update_contrast(value=None):
            value_label.configure(text=f'{self.satellite_contrast.get():.0%}')
            if self.map_edit is not None:self.map_edit.change_contrast()
        self.contrast_scale=ttk.Scale(panel,from_=0.25,to=20.0,variable=self.satellite_contrast,
                                     command=update_contrast,length=280)
        self.contrast_scale.pack(fill='x',pady=5)
        def reset_contrast():
            self.satellite_contrast.set(1.0)
            update_contrast()
        self.contrast_reset_button=ttk.Button(panel,text=self.tr('Reset contrast'),command=reset_contrast)
        self.contrast_reset_button.pack(fill='x')
        ttk.Button(panel,text=self.tr('Close'),command=window.destroy).pack(fill='x',pady=(12,0))
        value_label.configure(text=f'{self.satellite_contrast.get():.0%}')
        self.compact_widgets(window)
        window.update_idletasks()
        width,height=window.winfo_reqwidth(),window.winfo_reqheight()
        button=self.map_settings_button
        x=button.winfo_rootx()+button.winfo_width()-width
        y=button.winfo_rooty()+button.winfo_height()+5
        x=max(0,min(x,window.winfo_screenwidth()-width))
        y=max(0,min(y,window.winfo_screenheight()-height-40))
        window.geometry(f'+{x}+{y}')

    def compact_widgets(self, parent):
        # Tk scaling affects fonts, but pixel dimensions need their own conversion.
        def scaled(value):
            values = value if isinstance(value, (tuple, list)) else self.root.tk.splitlist(str(value))
            return tuple(round(float(str(v)) * self.ui_scale) for v in values)
        for widget in parent.winfo_children():
            options = widget.keys()
            for name in ('padx', 'pady', 'padding'):
                if name in options:
                    widget.configure(**{name: scaled(widget.cget(name))})
            if widget is self.gutter:
                widget.configure(width=max(1, round(widget.winfo_pixels(widget.cget('width')) * self.ui_scale)))
            if isinstance(widget, ttk.Treeview):
                for column in ('#0', *widget.cget('columns')):
                    widget.column(column, width=round(widget.column(column, 'width') * self.ui_scale),
                                  minwidth=round(widget.column(column, 'minwidth') * self.ui_scale))
            manager = widget.winfo_manager()
            if manager in ('pack', 'grid'):
                info = widget.pack_info() if manager == 'pack' else widget.grid_info()
                spacing = {name: scaled(info[name]) for name in ('padx', 'pady', 'ipadx', 'ipady') if name in info}
                if manager == 'pack':
                    widget.pack_configure(**spacing)
                else:
                    widget.grid_configure(**spacing)
            self.compact_widgets(widget)

    @staticmethod
    def allowed_text(value):
        return ''.join(char for char in value if ' ' <= char <= '~' or char in '\t\r\n')

    def filter_text_input(self,event):
        # Control characters are keyboard commands, not text to insert.
        if event.char and any(ord(char)>127 for char in event.char):return 'break'

    def paste_ascii(self,event):
        try:value=event.widget.clipboard_get()
        except tk.TclError:return 'break'
        value=self.allowed_text(value).replace('\r\n','\n').replace('\r','\n')
        if value:
            event.widget.edit_separator()
            self.root.tk.call('tk::TextInsert',event.widget,value)
            event.widget.edit_separator()
        return 'break'

    def shift_text_input(self,event):
        if event.state & 0x0004:return self.edit_shortcut(event)
        # Tk on Windows uses the extended Alt mask; bit 0x8 may be set
        # during ordinary text input and must not suppress shifted characters.
        alt_mask=0x20000 if self.root.tk.call('tk','windowingsystem')=='win32' else 0x0008
        if event.state & alt_mask:return
        if event.char and event.char.isprintable():
            value=self.allowed_text(event.char)
            if value:self.root.tk.call('tk::TextInsert',event.widget,value)
            return 'break'

    def edit_shortcut(self, event):
        key=event.keysym.lower()
        if event.widget is self.text and (key=='slash' or
                (self.root.tk.call('tk','windowingsystem')=='win32' and event.keycode==191)):
            self.toggle_line_comments()
            return 'break'
        if self.root.tk.call('tk', 'windowingsystem') == 'win32':
            key={65:'a',67:'c',70:'f',72:'h',86:'v',88:'x',90:'z'}.get(event.keycode,key)
        if event.widget is self.text and key in ('f','h'):
            self.find() if key=='f' else self.find_replace()
            return 'break'
        if key=='a':return self.select_all(event)
        if isinstance(event.widget,tk.Text) and key in ('c','v','x','z'):
            event.widget.event_generate({'c':'<<Copy>>','v':'<<Paste>>','x':'<<Cut>>','z':'<<Undo>>'}[key])
            return 'break'

    def toggle_line_comments(self):
        text=self.text
        selection=text.tag_ranges('sel')
        if selection:
            start,end=(text.index(index) for index in selection)
            first=int(start.split('.')[0]);last,column=map(int,end.split('.'))
            if column==0 and last>first:last-=1
        else:first=last=int(text.index('insert').split('.')[0])
        start,end=f'{first}.0',f'{last}.end'
        rows=text.get(start,end).split('\n')
        nonempty=[row for row in rows if row.strip()]
        if not nonempty:return
        uncomment=all(row.lstrip().startswith('//') for row in nonempty)
        result=[]
        for row in rows:
            if not row.strip():result.append(row);continue
            indent=len(row)-len(row.lstrip())
            result.append(row[:indent]+(row[indent+2:] if uncomment else '//'+row[indent:]))
        text.edit_separator()
        automatic=text.cget('autoseparators')
        text.configure(autoseparators=False)
        try:
            text.delete(start,end);text.insert(start,'\n'.join(result))
        finally:text.configure(autoseparators=automatic)
        text.edit_separator()
        if selection:
            text.tag_remove('sel','1.0','end');text.tag_add('sel',start,f'{last}.end')
        text.see('insert')

    def select_all(self, event):
        # Windows virtual key codes keep Ctrl+A working with a Russian layout.
        if event.keysym.lower() != 'a' and not (self.root.tk.call('tk', 'windowingsystem') == 'win32' and event.keycode == 65):
            return
        widget = event.widget
        if isinstance(widget, ttk.Treeview):
            nodes = []
            def visit(parent=''):
                for node in widget.get_children(parent):
                    nodes.append(node)
                    if widget.item(node, 'open'):
                        visit(node)
            visit()
            widget.selection_set(nodes)
        elif isinstance(widget, tk.Text):
            widget.tag_add('sel', '1.0', 'end-1c')
        return 'break'

    def capture_ui_text(self):
        def visit(widget):
            try:
                if 'text' in widget.keys() and not widget.cget('textvariable'):
                    self.localized_widgets.setdefault(widget,self.language.english(widget.cget('text')))
            except tk.TclError:
                pass
            for child in widget.winfo_children():visit(child)
        visit(self.root)

    def change_language(self,event=None):
        self.capture_ui_text()
        code='ru' if self.language_choice.get()=='Русский' else 'en'
        try:self.language.save(code)
        except OSError as error:
            messagebox.showerror('Language settings',str(error))
            return
        self.hide_syntax_tooltip()
        self.hide_airport_popup()
        for widget,source in list(self.localized_widgets.items()):
            if widget.winfo_exists():widget.configure(text=self.tr(source))
        self.language.refresh_variables()
        for tree,headings in ((self.layer_list,{'#0':'File','visible':'Visible','mode':'Display'}),):
            for column,label in headings.items():tree.heading(column,text=self.tr(label))
        self.update_layer_list()
        self.sync_display_mode()
        self.refresh()
        if self.problem_window and self.problem_window.winfo_exists():
            self.problem_window.title(self.tr('Sector problems' if self.problem_scope == 'sector' else 'File problems'))
            for column,label in (('#0','File'),('line','Line'),('message','Problem')):
                self.problem_list.heading(column,text=self.tr(label))
            self.fill_problem_list()

    def content(self):
        return self.text.get('1.0', 'end-1c')

    def follow_file_reference(self,event):
        index=self.text.index(f'@{event.x},{event.y}')
        number,column=map(int,index.split('.'))
        line=self.text.get(f'{number}.0',f'{number}.end')
        match=re.match(r'^\s*F;\s*(.+?)\s*$',line,re.I)
        if match is None or not match.start(1)<=column<match.end(1):
            return
        reference=match[1].split('//',1)[0].strip().rstrip(';').strip().strip('"')
        if not reference or ';' in reference or self.path is None:
            return
        self.hide_editor_popups()
        bases=[self.path.parent,*self.project_directories]
        if self.folder:
            bases.extend((self.folder,self.folder/'Include'))
        if self.path.suffix.lower()=='.isc':
            bases.extend(sector_directories(self.path,self.content()))
        target=next(((base/reference.replace('\\','/')).resolve() for base in bases
                     if (base/reference.replace('\\','/')).is_file()),None)
        if target is None:
            messagebox.showerror(self.tr('Files not found'),self.tr(f'File not found: {reference}'))
            return 'break'
        if self.load(target):
            for node in self.project_tree_nodes():
                values=self.tree.item(node,'values')
                if values and Path(values[0]).resolve()==target:
                    self.tree.selection_set(node)
                    self.tree.focus(node)
                    self.tree.see(node)
                    break
            self.text.focus_set()
        return 'break'

    def coordinate_link(self,number,column):
        line=self.text.get(f'{number}.0',f'{number}.end')
        if line.strip().startswith(('//',';','F;','[')):
            return None
        extension=self.path.suffix.lower() if self.path else ''
        if extension=='.isc':
            sections=re.findall(r'^\s*\[([^\]]+)\]',self.text.get('1.0',f'{number}.0'),re.M)
            extension=SYNTAX_SECTIONS.get(sections[-1].upper(),'') if sections else ''
        if extension in POINT_FIELDS:
            points=field_vertices(line,number,POINT_FIELDS[extension],self.references)
        elif extension=='.rw':
            points=field_vertices(line,number,7,self.references)+field_vertices(line,number,9,self.references)
        elif extension in GROUPED_TRACKS:
            points=field_vertices(line,number,2,self.references)
        else:
            points=vertices(line,number)
        return next((v for v in points if v.start<=column<v.end),None)

    def follow_text_link(self,event):
        number,column=map(int,self.text.index(f'@{event.x},{event.y}').split('.'))
        vertex=self.coordinate_link(number,column)
        if vertex is None:
            return self.follow_file_reference(event)
        self.hide_editor_popups()
        if self.path not in self.layers:
            self.add_layers([self.path])
        elif not self.layers[self.path]['visible']:
            self.set_file_visibility(self.path,True)
        self.text.mark_set('insert',f'{number}.{vertex.start}')
        self.focus_coordinate(vertex)
        return 'break'

    def clear_link_hover(self):
        self.text.tag_remove('link_hover','1.0','end')
        self.text.configure(cursor='xterm')

    def control_changed(self,pressed):
        self.control_held=pressed
        if not pressed:
            self.clear_link_hover()
            return
        x,y=self.text.winfo_pointerxy()
        self.update_link_hover(x-self.text.winfo_rootx(),y-self.text.winfo_rooty(),True)

    def update_link_hover(self,x,y,control):
        self.clear_link_hover()
        if not control:
            return
        self.text.configure(cursor='hand2')
        if not 0<=x<self.text.winfo_width() or not 0<=y<self.text.winfo_height():
            return
        number,column=map(int,self.text.index(f'@{x},{y}').split('.'))
        line=self.text.get(f'{number}.0',f'{number}.end')
        match=re.match(r'^\s*F;\s*(.+?)\s*$',line,re.I)
        if match and match.start(1)<=column<match.end(1):
            start,end=match.start(1),match.end(1)
        else:
            vertex=self.coordinate_link(number,column)
            if vertex is None:
                return
            start,end=vertex.start,vertex.end
        self.text.tag_add('link_hover',f'{number}.{start}',f'{number}.{end}')
        self.text.tag_raise('link_hover')
        self.text.tag_raise('sel')

    def airport_section_at_cursor(self):
        if self.path and self.path.suffix.lower() in ('.apt','.ap'):
            return True
        if not self.path or self.path.suffix.lower()!='.isc':
            return False
        before=self.text.get('1.0','insert')
        sections=re.findall(r'^\s*\[([^\]]+)\]',before,re.M)
        return bool(sections and sections[-1].upper() in ('AIRPORT','AIRPORTS'))

    def update_airport_hint(self,event=None):
        if self.text.tag_ranges('sel'):
            self.hide_airport_popup()
            return
        number,column=map(int,self.text.index('insert').split('.'))
        hint=editing_hint(self.path,self.content(),number,column)
        if hint is None:
            self.hide_airport_popup()
            self.airport_hint_dismissed=None
            return
        if self.airport_hint_dismissed==(self.path,str(number)):
            return
        self.active_format_hint=hint
        field=hint.fields[hint.index]
        name,description=(field[1],field[3]) if self.language.code=='ru' else (field[0],field[2])
        example_label='Пример' if self.language.code=='ru' else 'Example'
        example=f'\n{example_label}: {hint.example}' if hint.example else ''
        self.airport_hint_text.set(f'{hint.format}{example}')
        box=self.text.bbox('insert')
        if box is None:
            self.hide_airport_popup()
            return
        if self.airport_popup is None:
            popup=tk.Toplevel(self.root)
            popup.overrideredirect(True)
            popup.configure(background='#65533e',padx=1,pady=1)
            body=tk.Frame(popup,background='#1c1c1c')
            body.pack()
            self.format_hint_view=tk.Text(body,background='#1c1c1c',foreground='#929292',
                                         font=('Segoe UI',9),wrap='word',borderwidth=0,highlightthickness=0,
                                         padx=10,pady=8,takefocus=False,cursor='arrow')
            self.format_hint_view.tag_configure('current_field',foreground='#ffffff',font=('Segoe UI',9,'bold'))
            self.format_hint_view.bind('<Button-1>',lambda e:'break')
            self.format_hint_view.pack(side='left')
            tk.Button(body,text='×',command=self.dismiss_airport_hint,background='#1c1c1c',foreground='#dddddd',
                      borderwidth=0,takefocus=False).pack(side='right',anchor='n',padx=5,pady=5)
            self.airport_popup=popup
        popup=self.airport_popup
        content=self.airport_hint_text.get()
        view=self.format_hint_view
        view.configure(state='normal',width=min(75,max(30,max(map(len,content.splitlines())))),
                       height=sum(max(1,(len(row)+74)//75) for row in content.splitlines()))
        view.delete('1.0','end')
        view.insert('1.0',content)
        field_name=field[0]
        start=hint.format.find(field_name)
        end=start+len(field_name)
        if start<0 and hint.format.startswith('F;'):
            start,end=2,len(hint.format)
        if start>=0:
            view.tag_add('current_field',f'1.0+{start}c',f'1.0+{end}c')
        view.configure(state='disabled')
        popup.update_idletasks()
        x=self.text.winfo_rootx()+box[0]
        y=self.text.winfo_rooty()+box[1]-popup.winfo_reqheight()-6
        if y<self.text.winfo_rooty():y=self.text.winfo_rooty()+box[1]+box[3]+6
        x=max(0,min(x,popup.winfo_screenwidth()-popup.winfo_reqwidth()-8))
        popup.geometry(f'+{x}+{max(0,y)}')

    def insert_format_template(self):
        if self.text.get('insert linestart','insert lineend').strip():
            return
        hint=getattr(self,'active_format_hint',None)
        if hint is None or not hint.example:
            return
        number=self.text.index('insert').split('.')[0]
        self.text.insert(f'{number}.0',hint.example)
        self.text.mark_set('insert',f'{number}.0')
        self.text.focus_set()
        self.update_airport_hint()

    def hide_airport_popup(self):
        if self.airport_popup is not None:
            self.airport_popup.destroy()
            self.airport_popup=None

    def dismiss_airport_hint(self):
        self.airport_hint_dismissed=(self.path,self.text.index('insert').split('.')[0])
        self.hide_airport_popup()
        self.text.focus_set()

    def highlight_airports(self,value):
        tags=('airport_id','airport_number','airport_name','airport_separator')
        for tag in tags:
            self.text.tag_remove(tag,'1.0','end')
        active=bool(self.path and self.path.suffix.lower() in ('.apt','.ap'))
        for number,line in enumerate(value.splitlines(),1):
            stripped=line.strip()
            if stripped.startswith('['):
                active=stripped.split(']')[0][1:].upper() in ('AIRPORT','AIRPORTS')
                continue
            if not active or not stripped or stripped.startswith(('//',';','F;')):
                continue
            matches=list(re.finditer(r'([^;]*)(?:;|$)',line))
            for index,match in enumerate(matches):
                tag='airport_id' if index==0 else 'airport_number' if index in (1,2,6,7) else 'airport_name' if index==5 else None
                if tag and match[1]:
                    self.text.tag_add(tag,f'{number}.{match.start(1)}',f'{number}.{match.end(1)}')
            for match in re.finditer(';',line):
                self.text.tag_add('airport_separator',f'{number}.{match.start()}',f'{number}.{match.end()}')

    def draw_line_numbers(self):
        self.gutter.delete('all')
        index = self.text.index('@0,0')
        while True:
            box = self.text.dlineinfo(index)
            if box is None:
                break
            number = index.split('.')[0]
            self.gutter.create_text(43, box[1], text=self.tr(number), anchor='ne',
                                    fill='#737373', font=('Consolas', 11))
            index = self.text.index(f'{index}+1line')

    def configure_window(self):
        if self.root.state() == 'withdrawn':
            return
        try:
            self.root.state('zoomed')
        except tk.TclError:
            self.root.attributes('-fullscreen', True)
        self.hide_system_header()

    def hide_system_header(self):
        if self.root.state() == 'withdrawn':
            return
        try:
            import ctypes
            from ctypes import wintypes
            user = ctypes.windll.user32
            user.GetParent.argtypes = (wintypes.HWND,)
            user.GetParent.restype = wintypes.HWND
            hwnd = user.GetParent(self.root.winfo_id())
            user.GetWindowLongW.argtypes = (wintypes.HWND, ctypes.c_int)
            user.GetWindowLongW.restype = wintypes.LONG
            user.SetWindowLongW.argtypes = (wintypes.HWND, ctypes.c_int, wintypes.LONG)
            user.SetWindowPos.argtypes = (wintypes.HWND, wintypes.HWND, ctypes.c_int, ctypes.c_int,
                                          ctypes.c_int, ctypes.c_int, wintypes.UINT)
            style = user.GetWindowLongW(hwnd, -16)
            user.SetWindowLongW(hwnd, -16, style & ~0x00C00000)
            user.SetWindowPos(hwnd, None, 0, 0, 0, 0, 0x0027)
        except (AttributeError, OSError, tk.TclError):
            self.root.attributes('-fullscreen', True)

    def toggle_maximize(self):
        if self.root.attributes('-fullscreen'):
            self.root.attributes('-fullscreen', False)
        else:
            self.root.state('normal' if self.root.state() == 'zoomed' else 'zoomed')
        self.root.after_idle(self.hide_system_header)

    def drag_window(self, event):
        try:
            import ctypes
            from ctypes import wintypes
            user = ctypes.windll.user32
            user.GetParent.argtypes = (wintypes.HWND,)
            user.GetParent.restype = wintypes.HWND
            user.SendMessageW.argtypes = (wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)
            user.SendMessageW.restype = ctypes.c_ssize_t
            hwnd = user.GetParent(self.root.winfo_id())
            user.ReleaseCapture()
            user.SendMessageW(hwnd, 0x00A1, 2, 0)
        except (AttributeError, OSError):
            pass

    def guard(self):
        if self.content() == self.original:
            return True
        if self.path and self.autosave_enabled.get() and self.autosave():
            return True
        answer = messagebox.askyesnocancel(self.tr('Unsaved changes'), self.tr('Save changes before continuing?'))
        return False if answer is None else (self.save() if answer else True)

    def load(self, path, preserve_view=False, guarded=False):
        if not guarded and not self.guard():
            return False
        try:
            raw = Path(path).read_bytes()
            if b'\x00' in raw:
                raise ValueError('Binary file or UTF-16; UTF-8 and Windows-1251 are supported.')
            try:
                value = raw.decode('utf-8-sig')
                self.encoding = 'utf-8-sig' if raw.startswith(b'\xef\xbb\xbf') else 'utf-8'
            except UnicodeDecodeError:
                value = raw.decode('cp1251')
                self.encoding = 'cp1251'
            self.newline = '\r\n' if b'\r\n' in raw else '\n'
            self.disk = raw
            if self.path in self.layers:
                self.layers[self.path]['text'] = self.original
            self.path = Path(path).resolve()
            self.display_modes.setdefault(self.path, default_mode(self.path))
            self.layers[self.path] = {'text': value.replace('\r\n', '\n'), 'visible': True}
            self.update_layer_list()
            if not preserve_view:
                self.map_view = None
            self.replace_content(value.replace('\r\n', '\n'))
            if self.path.suffix.lower() in ('.def','.isc'):
                _,defined=project_symbols({self.path:self.content()})
                if defined:
                    self.defined_colors.update(defined)
                    self.geometry_cache.clear()
                    self.render()
            self.remember_active_layer()
            self.layer_list.selection_remove(*self.layer_list.selection())
            self.sync_display_mode()
            return True
        except (OSError, ValueError) as error:
            messagebox.showerror(self.tr('Open file'), self.tr(str(error)))
            return False

    def replace_content(self, value):
        self.last_large_refresh=None
        self.hide_syntax_tooltip()
        if self.autosave_timer is not None:
            self.root.after_cancel(self.autosave_timer)
            self.autosave_timer = None
        self.text.delete('1.0', 'end')
        self.text.insert('1.0', value)
        self.original = value
        self.text.edit_reset()
        self.text.edit_modified(False)
        self.refresh()

    def open_dialog(self):
        extensions=sorted(set(SECTOR_EXTENSIONS)|set(FILE_MODES)|{'.sct','.plf'})
        paths = filedialog.askopenfilenames(title=self.tr('Open single file'),filetypes=[
            (self.tr('Supported files'), ' '.join('*'+extension for extension in extensions)),
            (self.tr('All files'), '*.*')])
        if paths:
            opener = self.open_sector_path if Path(paths[0]).suffix.lower() == '.isc' else self.load
            if opener(paths[0]) and len(paths) > 1:
                self.add_layers(paths)

    def open_sector(self):
        path = filedialog.askopenfilename(title=self.tr('Open Aurora sector'), filetypes=[(self.tr('Aurora sector'), '*.isc')])
        if path:
            self.open_sector_path(path)

    def open_sector_path(self, path):
        if not self.load(path):
            return False
        self.sector_path = self.path
        self.folder = self.path.parent
        loaded, missing = discover_sector(self.path, self.content())
        self.references, self.defined_colors = project_symbols(loaded)
        self.project_texts = loaded
        self.refresh_colour_scheme()
        self.project_files = set(loaded)
        self.problems.clear()
        self.syntax_cache.clear()
        self.project_directories = sector_directories(self.path, self.content())
        self.layer_list.selection_remove(*self.layer_list.selection())
        self.layers = {}
        for filename in loaded:
            self.display_modes.setdefault(filename, default_mode(filename))
        self.geometry_cache.clear()
        self.refresh_project_tree()
        self.update_layer_list()
        self.fit_map()
        self.status.set(f'Sector: {self.sector_path.name} · files loaded: {len(loaded)} · unavailable references: {len(missing)}')
        if missing:
            self.show_missing_files(missing)
        return True

    def open_double_clicked_file(self, path):
        if not self.load(path):
            return
        if Path(path).suffix.lower() == '.clr' and messagebox.askyesno(
                self.tr('Colour scheme'), self.tr('Apply the selected colour scheme?'),
                detail=Path(path).name, parent=self.root):
            try:
                colours = read_colour_scheme(Path(path))
            except (OSError, ValueError) as error:
                messagebox.showerror(self.tr('Colour scheme'), str(error), parent=self.root)
                return
            self.set_colour_scheme(Path(path).resolve(), colours)

    def set_colour_scheme(self, path, colours):
        self.scheme_path = path
        self.scheme_colors = dict(colours)
        self.geometry_cache.clear()
        self.last_map_scene = None
        self.canvas.configure(background=colours.get('RADARBACK', '#171717'))
        self.render()

    def restore_default_scheme(self):
        try:
            colours = read_colour_scheme(self.default_scheme_path)
        except (OSError, ValueError):
            colours = self.default_scheme_colors
        self.set_colour_scheme(self.default_scheme_path, colours)

    def map_context_menu(self, event):
        menu = self.context_menu()
        menu.add_command(label=self.tr('Restore default colour scheme'),
                         command=self.restore_default_scheme)
        self.popup_context(menu, event)

    def refresh_colour_scheme(self):
        # Sector references must not replace the user's explicitly selected scheme.
        try:
            colours = read_colour_scheme(self.scheme_path)
        except (OSError, ValueError):
            colours = self.scheme_colors
        self.set_colour_scheme(self.scheme_path, colours)

    def show_missing_files(self, missing):
        dialog = self.create_dialog()
        dialog.title(self.tr('Files not found'))
        dialog.configure(background='#242424')
        dialog.transient(self.root)
        dialog.resizable(True, True)
        banner = tk.Frame(dialog, background='#652727', padx=18, pady=14)
        banner.pack(fill='x')
        tk.Label(banner, text=self.tr('⚠  The application could not find the following files'),
                 background='#652727', foreground='#ffb4b4', font=('Segoe UI', 11, 'bold')).pack(anchor='w')
        tk.Label(dialog, text=self.tr('Check that these files exist and verify paths in the .isc file. Other sector files were loaded.'),
                 background='#242424', foreground='#dddddd', wraplength=570, justify='left', padx=18, pady=12).pack(fill='x')
        area = tk.Frame(dialog, background='#242424')
        area.pack(fill='both', expand=True, padx=18)
        details = tk.Text(area, height=min(12, max(3, len(missing))), width=70, wrap='word',
                          background='#111111', foreground='#ff9c9c', font=('Consolas', 10),
                          borderwidth=0, padx=10, pady=10)
        scroll = ttk.Scrollbar(area, command=details.yview)
        scroll.pack(side='right', fill='y')
        details.configure(yscrollcommand=scroll.set)
        details.pack(fill='both', expand=True)
        details.insert('1.0', '\n'.join(missing))
        details.configure(state='disabled')
        ttk.Button(dialog, text=self.tr('OK'), command=dialog.destroy).pack(pady=14)
        dialog.bind('<Escape>', lambda e: dialog.destroy())
        dialog.bind('<Return>', lambda e: dialog.destroy())
        dialog.update_idletasks()
        x = self.root.winfo_rootx() + (self.root.winfo_width()-dialog.winfo_width())//2
        y = self.root.winfo_rooty() + (self.root.winfo_height()-dialog.winfo_height())//2
        dialog.geometry(f'+{max(0,x)}+{max(0,y)}')
        dialog.grab_set()
        dialog.focus_set()

    def remember_active_layer(self):
        if self.path and self.path in self.layers:
            self.layers[self.path]['text'] = self.content()

    def add_layers_dialog(self):
        paths = filedialog.askopenfilenames(title=self.tr('Files for the map'), filetypes=[(self.tr('All files'), '*.*')])
        self.add_layers(paths)

    def add_selected_layers(self):
        paths = []
        for node in self.tree.selection():
            values = self.tree.item(node, 'values')
            if values:
                path = Path(values[0])
                if path.is_dir():
                    paths.extend(self.folder_map_files(path))
                elif path.is_file():
                    paths.append(path)
        self.add_layers(list(dict.fromkeys(paths)))

    def folder_map_files(self, folder):
        return sorted((path for path in folder.rglob('*') if path.is_file()
                       and not any(part.startswith('.') for part in path.relative_to(folder).parts)
                       and (path.suffix.lower() in ('.isc', '.txt', '.plf')
                            or FILE_MODES.get(path.suffix.lower()) in ('lines', 'points', 'polygon'))),
                      key=lambda path: str(path).lower())

    def add_folder_layers(self, folder):
        self.add_layers(self.folder_map_files(folder))

    def add_layers(self, paths):
        errors = []
        for filename in paths:
            path = Path(filename).resolve()
            self.display_modes.setdefault(path, default_mode(path))
            try:
                if path == self.path:
                    value = self.content()
                elif path in self.layers:
                    self.layers[path]['visible'] = True
                    continue
                else:
                    raw = path.read_bytes()
                    if b'\x00' in raw:
                        raise ValueError('Binary file or UTF-16')
                    try:
                        value = raw.decode('utf-8-sig')
                    except UnicodeDecodeError:
                        value = raw.decode('cp1251')
                self.layers[path] = {'text': value, 'visible': True}
                if path.suffix.lower() in ('.def','.isc'):
                    _,defined=project_symbols({path:value})
                    self.defined_colors.update(defined)
                    self.geometry_cache.clear()
            except (OSError, ValueError) as error:
                errors.append(f'{path.name}: {error}')
        self.update_layer_list()
        self.map_view = None
        self.render()
        if errors:
            messagebox.showerror(self.tr('Map layers'), self.tr('\n'.join(errors)))

    def update_layer_list(self):
        selected = self.selected_layer_paths()
        self.layer_list.delete(*self.layer_list.get_children())
        for index, (path, layer) in enumerate(self.layers.items()):
            self.layer_list.insert('', 'end', iid=str(index), text=path.name,
                                   image=self.warning_icon if path.suffix.lower() in ('.plf','.txt') else '',
                                   values=(self.tr('Yes' if layer['visible'] else 'No'), self.mode_label(path)))
            if path in selected:
                self.layer_list.selection_add(str(index))

    def mode_label(self, path):
        if path and Path(path).suffix.lower() in FILE_MODES:
            return self.tr(next(label for label, mode in DISPLAY_MODES.items() if mode == default_mode(path)))
        mode = self.display_modes.get(path, 'auto')
        return self.tr(next(label for label, value in DISPLAY_MODES.items() if value == mode))

    def sync_display_mode(self, event=None):
        paths = self.selected_layer_paths()
        self.mode_target.set(f'Selected layers display: {len(paths)}' if paths else 'Current file display')
        modes = {self.mode_label(path) for path in paths or [self.path]}
        self.mode_choice.set(modes.pop() if len(modes) == 1 else '')
        targets = paths or [self.path]
        locked = all(path and Path(path).suffix.lower() in FILE_MODES for path in targets)
        self.mode_box.configure(state='disabled' if locked else 'readonly',
                                values=sorted({self.mode_label(path) for path in targets}) if locked else [self.tr(label) for label in DISPLAY_MODES])

    def set_display_mode(self, event=None):
        mode = DISPLAY_MODES.get(self.language.english(self.mode_choice.get()))
        if mode is None:
            return
        for path in self.selected_layer_paths() or [self.path]:
            self.display_modes[path] = default_mode(path) if path and Path(path).suffix.lower() in FILE_MODES else mode
        self.update_layer_list()
        self.sync_display_mode()
        self.render()

    def selected_layer_paths(self):
        paths = list(self.layers)
        return [paths[int(node)] for node in self.layer_list.selection() if int(node) < len(paths)]

    def context_menu(self):
        return tk.Menu(self.root, tearoff=False, background='#1c1c1c', foreground='#dedede',
                       activebackground='#383838', activeforeground='white',
                       disabledforeground='#777777', borderwidth=1)

    def popup_context(self, menu, event):
        try:
            menu.tk_popup(event.x_root,event.y_root)
        finally:
            menu.grab_release()

    def file_context_menu(self,event):
        node=self.tree.identify_row(event.y)
        if node:
            if node not in self.tree.selection():
                self.tree.selection_set(node)
            self.tree.focus(node)
        else:
            self.tree.selection_remove(*self.tree.selection())
            self.tree.focus('')
        values=self.tree.item(node,'values') if node else ()
        path=Path(values[0]) if values else None
        menu=self.context_menu()
        if path and path.is_dir():
            menu.add_command(label=self.tr('Add folder files to map'),
                             command=lambda:self.add_folder_layers(path))
            menu.add_separator()
        if path and path.is_file():
            menu.add_command(label=self.tr('Open in editor'),command=lambda:self.load(path))
            self.add_file_rename_menu(menu, path)
            menu.add_command(label=self.tr('Add selected to map'),command=self.add_selected_layers)
            self.add_display_menu(menu,[path])
            if path in self.layers:
                menu.add_command(label=self.tr('Hide on map' if self.layers[path]['visible'] else 'Show on map'),
                                 command=lambda:self.set_file_visibility(path,not self.layers[path]['visible']))
                menu.add_command(label=self.tr('Remove from map'),command=lambda:self.remove_file_layer(path))
            menu.add_command(label=self.tr('Check syntax'),command=lambda:self.check_context_file(path))
            menu.add_command(label=self.tr('Copy path'),command=lambda:self.copy_file_path(path))
            menu.add_separator()
        menu.add_command(label=self.tr('Add files to map…'),command=self.add_layers_dialog)
        menu.add_command(label=self.tr('Create file here'),command=self.create_file,state='normal' if self.folder else 'disabled')
        menu.add_command(label=self.tr('Create folder here'),command=self.create_folder,state='normal' if self.folder else 'disabled')
        self.popup_context(menu,event)

    def add_file_rename_menu(self, menu, path):
        menu.add_command(label=self.tr('Rename file…'), command=lambda:self.rename_file_dialog(path))
        menu.add_command(label=self.tr('Delete file…'),command=lambda:self.delete_file(path))
        extensions = self.context_menu()
        for extension in SECTOR_EXTENSIONS:
            extensions.add_command(label=extension, state='disabled' if path.suffix.lower()==extension else 'normal',
                                   command=lambda ext=extension:self.rename_file(path, path.with_suffix(ext).name))
        menu.add_cascade(label=self.tr('Change extension'), menu=extensions)

    def rename_file_dialog(self, path):
        name = simpledialog.askstring(self.tr('Rename file…'), self.tr('New file name:'),
                                      initialvalue=path.name, parent=self.root)
        if name:
            self.rename_file(path, name)

    def rename_file(self, path, name):
        path = Path(path).resolve()
        if (Path(name).name != name or any(c in name for c in '<>:"/\\|?*')
                or name in ('', '.', '..') or name.endswith((' ', '.'))):
            messagebox.showerror(self.tr('Rename file…'),
                                 self.tr('Enter a name without a path or invalid characters.'))
            return False
        target = path.with_name(name)
        if str(target) == str(path):
            return True
        try:
            if target.exists() and not target.samefile(path):
                raise FileExistsError(self.tr('A file with this name already exists.'))
            path.rename(target)
        except OSError as error:
            messagebox.showerror(self.tr('Rename file…'), str(error), parent=self.root)
            return False
        self.project_files.discard(path)
        self.project_files.add(target)
        self.layer_list.selection_remove(*self.layer_list.selection())
        self.syntax_cache.pop(path, None)
        for mapping in (self.layers, self.project_texts, self.problems, self.display_modes):
            if path in mapping:
                mapping[target] = mapping.pop(path)
        self.display_modes[target] = default_mode(target)
        if self.path == path:
            self.path = target
        if self.sector_path == path:
            self.sector_path = target
        if self.scheme_path == path:
            self.scheme_path = target
        self.geometry_cache.clear()
        self.last_map_scene = None
        self.refresh_project_tree(renamed={path:target})
        self.update_layer_list()
        self.sync_display_mode()
        self.refresh()
        self.status.set('File renamed. Update F; references to this file in the sector.')
        return True

    def delete_file(self,path):
        path=Path(path).resolve()
        if not path.is_file():return False
        if not messagebox.askyesno(self.tr('Delete file…'),
                                  self.tr('Delete this file permanently?')+'\n'+str(path),parent=self.root):
            return False
        try:
            path.unlink()
        except OSError as error:
            messagebox.showerror(self.tr('Delete file…'),str(error),parent=self.root)
            return False
        self.project_files.discard(path)
        self.layer_list.selection_remove(*self.layer_list.selection())
        for mapping in (self.layers,self.project_texts,self.problems,self.display_modes,self.syntax_cache,self.geometry_cache):
            mapping.pop(path,None)
        if self.map_edit is not None:self.map_edit.cancel()
        if self.path==path:
            self.path,self.disk=None,None
            self.replace_content('')
            self.save_status.set('')
        if self.sector_path==path:self.sector_path=None
        self.last_map_scene=None
        self.refresh_project_tree()
        self.update_layer_list()
        self.sync_display_mode()
        self.refresh()
        self.render()
        self.status.set(self.tr('File deleted:')+' '+str(path))
        return True

    def set_file_visibility(self,path,visible):
        if path in self.layers:
            self.layers[path]['visible']=visible
            self.update_layer_list()
            self.render()

    def remove_file_layer(self,path):
        self.layer_list.selection_remove(*self.layer_list.selection())
        self.layers.pop(path,None)
        self.update_layer_list()
        self.sync_display_mode()
        self.render()

    def copy_file_path(self,path):
        self.root.clipboard_clear()
        self.root.clipboard_append(str(path))

    def check_context_file(self,path):
        try:
            self.syntax_cache.pop(path,None)
            self.check_file_syntax(path,self.content() if path==self.path else read_sector_text(path))
            self.update_problem_icons()
            if path==self.path:
                self.refresh()
            self.show_problems(path=path)
        except (OSError,ValueError) as error:
            messagebox.showerror(self.tr('Syntax check'),self.tr(str(error)))

    def layer_context_menu(self,event):
        node=self.layer_list.identify_row(event.y)
        if not node:
            menu=self.context_menu()
            menu.add_command(label=self.tr('Add files to map…'),command=self.add_layers_dialog)
            self.popup_context(menu,event)
            return
        if node not in self.layer_list.selection():
            self.layer_list.selection_set(node)
        self.layer_list.focus(node)
        self.sync_display_mode()
        path=list(self.layers)[int(node)]
        menu=self.context_menu()
        menu.add_command(label=self.tr('Open in editor'),command=lambda:self.load(path))
        self.add_file_rename_menu(menu, path)
        menu.add_command(label=self.tr('Show selected'),command=lambda:self.set_selected_visibility(True))
        menu.add_command(label=self.tr('Hide selected'),command=lambda:self.set_selected_visibility(False))
        menu.add_command(label=self.tr('Show / hide layer'),command=self.toggle_layers)
        menu.add_command(label=self.tr('Remove selected from map'),command=self.remove_layers)
        self.add_display_menu(menu,self.selected_layer_paths())
        menu.add_separator()
        menu.add_command(label=self.tr('Add files to map…'),command=self.add_layers_dialog)
        menu.add_command(label=self.tr('Fit map'),command=self.fit_map)
        menu.add_command(label=self.tr('Check syntax'),command=lambda:self.check_context_file(path))
        menu.add_command(label=self.tr('Copy path'),command=lambda:self.copy_file_path(path))
        self.popup_context(menu,event)

    def add_display_menu(self,menu,targets):
        modes=self.context_menu()
        if all(p.suffix.lower() in FILE_MODES for p in targets):
            modes.add_command(label=self.tr('Display mode is fixed by the file format'),state='disabled')
        else:
            for label in DISPLAY_MODES:
                modes.add_command(label=self.tr(label),command=lambda name=label:self.apply_context_mode(targets,name))
        menu.add_cascade(label=self.tr('Display'),menu=modes)

    def apply_context_mode(self,paths,label):
        for path in paths:
            self.display_modes[path]=default_mode(path) if path.suffix.lower() in FILE_MODES else DISPLAY_MODES[label]
        self.update_layer_list()
        self.sync_display_mode()
        self.render()

    def choose_context_mode(self,label):
        self.mode_choice.set(label)
        self.set_display_mode()

    def set_selected_visibility(self,visible):
        for path in self.selected_layer_paths():
            self.layers[path]['visible']=visible
        self.update_layer_list()
        self.render()

    def toggle_layers(self):
        for path in self.selected_layer_paths():
            self.layers[path]['visible'] = not self.layers[path]['visible']
        self.update_layer_list()
        self.render()

    def remove_layers(self):
        selected = self.selected_layer_paths()
        self.layer_list.selection_remove(*self.layer_list.selection())
        for path in selected:
            del self.layers[path]
        self.update_layer_list()
        self.render()

    def open_layer(self, event):
        node = self.layer_list.identify_row(event.y)
        if node:
            self.open_double_clicked_file(list(self.layers)[int(node)])

    def refresh_project_tree(self,renamed=None):
        if self.folder is None:
            return
        renamed=renamed or {}
        def node_path(node):
            values=self.tree.item(node,'values')
            if not values:return None
            path=Path(values[0])
            return renamed.get(path,path)
        opened={node_path(node) for node in self.project_tree_nodes() if self.tree.item(node,'open')}
        selected={node_path(node) for node in self.tree.selection()}
        focused=node_path(self.tree.focus()) if self.tree.focus() else None
        scroll=self.tree.yview()[0]
        self.tree.delete(*self.tree.get_children())
        nodes = {self.folder: ''}
        paths = set(self.project_files)
        for directory in self.project_directories:
            paths.add(directory)
            paths.update(directory.rglob('*'))
        for path in list(paths):
            if path.is_relative_to(self.folder):
                paths.update(parent for parent in path.parents if parent != self.folder and parent.is_relative_to(self.folder))
        for path in sorted(paths, key=lambda p: (len(p.parts), str(p).lower())):
            if not path.is_relative_to(self.folder) or not path.exists():
                continue
            if any(p.startswith('.') for p in path.relative_to(self.folder).parts):
                continue
            parent = nodes.get(path.parent)
            if parent is None:
                continue
            node = self.tree.insert(parent, 'end', text=path.name, values=(str(path),),open=path in opened)
            if path in selected:self.tree.selection_add(node)
            if path==focused:self.tree.focus(node)
            if path.is_dir():
                nodes[path] = node
        self.tree.yview_moveto(scroll)
        self.update_problem_icons()
        if self.syntax_timer is not None:
            self.root.after_cancel(self.syntax_timer)
        pending = [Path(self.tree.item(node,'values')[0]) for node in self.project_tree_nodes()
                   if Path(self.tree.item(node,'values')[0]).is_file()]
        def scan():
            self.syntax_timer = None
            for _ in range(min(8,len(pending))):
                path=pending.pop(0)
                try:
                    value=self.content() if path==self.path else read_sector_text(path)
                    self.check_file_syntax(path,value)
                except (OSError,ValueError) as error:
                    self.problems[path]=[Problem(1,0,1,f'Could not read file: {error}')]
            self.update_problem_icons()
            if pending:
                self.syntax_timer=self.root.after(10,scan)
        self.syntax_timer=self.root.after(10,scan)

    def project_tree_nodes(self, parent=''):
        result=[]
        for node in self.tree.get_children(parent):
            result.append(node)
            result.extend(self.project_tree_nodes(node))
        return result

    def check_file_syntax(self,path,value):
        references=self.references if self.sector_path else None
        # File references are rechecked so creating a missing file clears its error.
        files=dict(self.project_texts)
        if self.path:files[self.path]=self.content()
        _,live_colors=project_symbols(files)
        colors={**self.scheme_colors,**self.defined_colors,**live_colors}
        key=(value,id(references),tuple(sorted(colors.items())))
        if self.syntax_cache.get(path)!=key or re.search(r'^\s*F;',value,re.M):
            bases=[*self.project_directories,*([self.folder,self.folder/'Include'] if self.folder else [])]
            if Path(path).suffix.lower()=='.isc':
                bases.extend(sector_directories(path,value))
                bases.extend((Path(path).parent,Path(path).parent/'Include'))
            self.problems[path]=check_syntax(path,value,bases,references,colors)
            self.syntax_cache[path]=key
        return self.problems.get(path,[])

    def syntax_hint(self,event):
        control=self.control_held or bool(getattr(event,'state',0)&0x0004)
        if hasattr(event,'x'):
            self.update_link_hover(event.x,event.y,control)
        if control:
            self.hide_editor_popups()
            return
        if getattr(event,'state',0) & 0x0100 or self.text.tag_ranges('sel'):
            self.hide_editor_popups()
            return
        index=self.text.index(f'@{event.x},{event.y}')
        number,column=map(int,index.split('.'))
        issue=next((p for p in self.problems.get(self.path,[]) if p.line==number and p.start<=column<p.end),None)
        if issue == self.hover_problem:
            return
        self.hide_syntax_tooltip()
        if issue:
            self.hover_problem=issue
            self.status.set(f'Line {number}: {issue.message}')
            x,y=event.x_root,event.y_root
            self.tooltip_timer=self.root.after(350,lambda:self.show_syntax_tooltip(issue,x,y))

    def hide_syntax_tooltip(self):
        if self.tooltip_timer is not None:
            self.root.after_cancel(self.tooltip_timer)
            self.tooltip_timer=None
        if self.syntax_tooltip is not None:
            self.syntax_tooltip.destroy()
            self.syntax_tooltip=None
        self.hover_problem=None

    def hide_editor_popups(self):
        self.hide_syntax_tooltip()
        self.hide_airport_popup()

    def show_syntax_tooltip(self,issue,x,y):
        self.tooltip_timer=None
        tip=tk.Toplevel(self.root)
        tip.overrideredirect(True)
        tip.configure(background='#824040',padx=1,pady=1)
        panel=tk.Frame(tip,background='#302323',padx=12,pady=9)
        panel.pack()
        tk.Label(panel,text=self.tr(f'⚠ Syntax warning · Line {issue.line}'),background='#302323',foreground='#ff9c9c',
                 font=('Segoe UI',9,'bold'),anchor='w').pack(fill='x')
        tk.Label(panel,text=self.tr(issue.message),background='#302323',foreground='#eeeeee',font=('Segoe UI',9),
                 wraplength=440,justify='left',anchor='w').pack(fill='x',pady=(5,0))
        tip.update_idletasks()
        tip.geometry(f'+{max(0,min(x+12,tip.winfo_screenwidth()-tip.winfo_reqwidth()-8))}+'
                     f'{max(0,min(y+20,tip.winfo_screenheight()-tip.winfo_reqheight()-8))}')
        self.syntax_tooltip=tip

    def update_problem_icons(self):
        errors=[path for path,issues in self.problems.items() if any(i.severity=='error' for i in issues)]
        for node in self.project_tree_nodes():
            path=Path(self.tree.item(node,'values')[0])
            bad=path in errors or (path.is_dir() and any(p.is_relative_to(path) for p in errors))
            self.tree.item(node,image=self.warning_icon if path.is_file() and path.suffix.lower() in ('.plf','.txt') else self.error_icon if bad else '')
        self.problem_count.set(f'Problems: {len(self.problems.get(self.path, []))}')
        if self.problem_window and self.problem_window.winfo_exists():
            self.fill_problem_list()

    def show_problems(self, sector=False, path=None):
        self.problem_scope = 'sector' if sector else 'file'
        self.problem_path = path
        if self.problem_window and self.problem_window.winfo_exists():
            self.problem_window.title(self.tr('Sector problems' if sector else 'File problems'))
            self.fill_problem_list()
            self.problem_window.lift()
            return
        self.problem_window=self.create_dialog()
        self.problem_window.title(self.tr('Sector problems' if sector else 'File problems'))
        self.problem_window.geometry('850x350')
        self.problem_window.configure(background='#242424')
        self.problem_list=ttk.Treeview(self.problem_window,columns=('line','message'),show='tree headings')
        self.problem_list.heading('#0',text=self.tr('File'))
        self.problem_list.heading('line',text=self.tr('Line'))
        self.problem_list.heading('message',text=self.tr('Problem'))
        self.problem_list.column('line',width=60,stretch=False)
        self.problem_list.column('message',width=500)
        self.problem_list.pack(fill='both',expand=True,padx=8,pady=8)
        self.problem_list.bind('<Double-1>',self.open_problem)
        self.problem_list.bind('<<TreeviewSelect>>', self.update_quick_fix)
        self.quick_fix_button = ttk.Button(self.problem_window, text=self.tr('Fix automatically'),
                                           command=self.fix_selected_problem, state='disabled')
        self.quick_fix_button.pack(anchor='e', padx=8, pady=(0,8))
        self.localized_widgets[self.quick_fix_button] = 'Fix automatically'
        self.fill_problem_list()

    def fill_problem_list(self):
        self.problem_list.delete(*self.problem_list.get_children())
        self.problem_targets={}
        paths = sorted(self.project_files) if self.problem_scope == 'sector' else [self.problem_path or self.path]
        for path in paths:
            for issue in self.problems.get(path, []):
                node=self.problem_list.insert('', 'end',text=path.name,image=self.warning_icon if issue.severity=='warning' else self.error_icon,values=(issue.line,self.tr(issue.message)))
                self.problem_targets[node]=(path,issue)
        self.update_quick_fix()

    def selected_quick_fix(self):
        selected = self.problem_list.selection()
        target = self.problem_targets.get(selected[0]) if len(selected) == 1 else None
        if target and target[1].message == 'A data row must end with a semicolon':
            return target
        return None

    def update_quick_fix(self, event=None):
        self.quick_fix_button.configure(state='normal' if self.selected_quick_fix() else 'disabled')

    def fix_selected_problem(self):
        target = self.selected_quick_fix()
        if target is None:
            return
        path, issue = target
        if path != self.path and not self.load(path):
            return
        # Recheck the live buffer: a background scan or edit may have made the row stale.
        self.syntax_cache.pop(path, None)
        if issue not in self.check_file_syntax(path, self.content()):
            self.update_problem_icons()
            return
        raw = self.text.get(f'{issue.line}.0', f'{issue.line}.end')
        data = raw.split('//', 1)[0].rstrip()
        if not data or data.endswith(';'):
            return
        index = f'{issue.line}.{len(data)}'
        self.text.edit_separator()
        self.text.insert(index, ';')
        self.text.edit_separator()
        self.text.mark_set('insert', f'{index}+1c')
        self.text.see(index)
        self.changed()
        self.refresh()

    def open_problem(self,event):
        node=self.problem_list.identify_row(event.y)
        if node not in self.problem_targets:
            return
        path,issue=self.problem_targets[node]
        if path!=self.path and not self.load(path):
            return
        self.text.mark_set('insert',f'{issue.line}.{issue.start}')
        self.text.see(f'{issue.line}.{issue.start}')
        self.text.focus_set()
        self.status.set(issue.message)

    def creation_target(self, title):
        if self.folder is None:
            messagebox.showinfo(self.tr(title), self.tr('Open an .isc sector first.'))
            return None
        base = self.folder
        values = self.tree.item(self.tree.focus(), 'values')
        if values:
            selected = Path(values[0])
            base = selected if selected.is_dir() else selected.parent
        name = simpledialog.askstring(self.tr(title), self.tr(f'Name in folder {base.name}:'), parent=self.root)
        if not name:
            return None
        target = (base/name).resolve()
        if (not target.is_relative_to(self.folder.resolve()) or Path(name).name != name
                or any(c in name for c in '<>:"/\\|?*') or name in ('.', '..') or name.endswith((' ', '.'))):
            messagebox.showerror(self.tr(title), self.tr('Enter a name without a path or invalid characters.'))
            return None
        return target

    def create_file(self):
        target = self.creation_target('Create file')
        if target is None or not self.guard():
            return
        try:
            with target.open('x', encoding='utf-8'):
                pass
            self.project_files.add(target)
            self.refresh_project_tree()
            self.load(target, guarded=True)
            self.status.set(f'File created: {target} · add an F; reference to the appropriate .isc section to include it in Aurora')
        except OSError as error:
            messagebox.showerror(self.tr('Create file'), self.tr(str(error)))

    def create_folder(self):
        target = self.creation_target('Create folder')
        if target is None:
            return
        try:
            target.mkdir()
            self.project_files.add(target)
            self.refresh_project_tree()
            self.status.set(f'Folder created: {target}')
        except OSError as error:
            messagebox.showerror(self.tr('Create folder'), self.tr(str(error)))

    def select_file(self, event):
        node = self.tree.focus()
        values = self.tree.item(node, 'values')
        if values and Path(values[0]).is_file():
            self.open_double_clicked_file(values[0])

    def new(self):
        if self.guard():
            if self.path in self.layers:
                self.layers[self.path]['text'] = self.original
            self.path, self.disk, self.encoding = None, None, 'utf-8'
            self.replace_content('; New Aurora sector\n[FIXES]\n')
            self.layer_list.selection_remove(*self.layer_list.selection())
            self.sync_display_mode()

    def save_as(self):
        target = filedialog.asksaveasfilename(initialfile=self.path.name if self.path else 'sector.isc', defaultextension='.isc', filetypes=[(self.tr('Aurora'), '*.isc'), (self.tr('All files'), '*.*')])
        return self.write(Path(target), False) if target else False

    def save(self):
        return self.write(self.path, True) if self.path else self.save_as()

    def write(self, target, check, automatic=False):
        self.save_status.set('Project is saving…')
        self.root.update_idletasks()
        try:
            if check and (not target.exists() or target.read_bytes() != self.disk):
                self.status.set('Not saved: another application changed or deleted the file. Your edits remain in the editor.')
                self.save_status.set('Project not saved')
                if not automatic:
                    messagebox.showerror(self.tr('File conflict'), self.tr('Another application changed this file. Save a copy with Ctrl+Shift+S or copy your edits before reopening it.'))
                return False
            data = self.content().replace('\n', self.newline).encode(self.encoding)
            temp = target.with_name(target.name + '.tmp')
            temp.write_bytes(data)
            temp.replace(target)
            target = target.resolve()
            if target != self.path:
                self.display_modes[target] = self.display_modes.get(self.path, 'auto')
                self.layers[target] = {'text': self.content(), 'visible': True}
                self.update_layer_list()
            self.path, self.disk, self.original = target, data, self.content()
            if target==self.scheme_path.resolve():
                self.scheme_colors=read_colour_scheme(target)
                self.geometry_cache.clear()
                self.last_map_scene=None
                self.canvas.configure(background=self.scheme_colors.get('RADARBACK','#171717'))
            if self.sector_path:
                self.project_texts[target] = self.content()
                references, colors = project_symbols(self.project_texts)
                if references != self.references or colors != self.defined_colors:
                    self.references, self.defined_colors = references, colors
                    self.geometry_cache.clear()
            elif target.suffix.lower() in ('.def','.isc'):
                _,defined=project_symbols({target:self.content()})
                self.defined_colors.update(defined)
                self.geometry_cache.clear()
            if target.suffix.lower()=='.isc':
                self.refresh_colour_scheme()
            self.refresh()
            self.sync_display_mode()
            self.status.set(f'Saved: {target} · {self.encoding}')
            self.save_status.set('Project saved')
            return True
        except (OSError, UnicodeError) as error:
            self.status.set(f'Not saved: {error}')
            self.save_status.set('Project not saved')
            if not automatic:
                messagebox.showerror(self.tr('Save file'), self.tr(str(error)))
            return False

    def toggle_autosave(self):
        if self.autosave_timer is not None:
            self.root.after_cancel(self.autosave_timer)
            self.autosave_timer=None
        if self.autosave_enabled.get():
            self.header_save_button.pack_forget()
            if self.path and self.content()!=self.original:
                self.autosave_timer=self.root.after(500,self.autosave)
        else:self.header_save_button.pack(side='left',padx=(6,0))

    def autosave(self):
        if self.autosave_timer is not None:
            self.root.after_cancel(self.autosave_timer)
            self.autosave_timer = None
        if self.content() == self.original:
            return True
        if not self.autosave_enabled.get():
            self.save_status.set('Unsaved changes')
            return True
        if self.path is None:
            self.save_status.set('Project not saved')
            self.status.set('Create a file in the sector or choose a path with Ctrl+S to enable autosave.')
            return False
        return self.write(self.path, True, automatic=True)

    def changed(self, event=None):
        if not self.text.edit_modified():
            return
        self.text.edit_modified(False)
        self.save_status.set('Unsaved changes' if self.content()!=self.original else 'Project saved')
        self.hide_syntax_tooltip()
        if self.timer:
            self.root.after_cancel(self.timer)
        self.timer = self.root.after(350, self.refresh)
        if self.autosave_timer is not None:
            self.root.after_cancel(self.autosave_timer)
        self.autosave_timer = self.root.after(500, self.autosave) if self.autosave_enabled.get() else None

    def refresh(self):
        self.timer = None
        value = self.content()
        self.root.title(self.tr(f'{"* " if value != self.original else ""}{self.path.name if self.path else "New file"} — Aurora Sector Editor'))
        self.window_title.set(self.root.title())
        self.draw_line_numbers()
        large_geo=bool(self.path and self.path.suffix.lower()=='.geo' and len(value)>150000)
        paint=value
        offset=0
        if large_geo:
            first=max(1,int(self.text.index('@0,0').split('.')[0])-30)
            last=min(first+500,int(self.text.index(f'@0,{self.text.winfo_height()}').split('.')[0])+30)
            last=max(last,first+60)
            key=(self.path,value,first,last)
            if self.last_large_refresh==key:
                self.update_airport_hint()
                return
            self.last_large_refresh=key
            offset=first-1
            paint=self.text.get(f'{first}.0',f'{last+1}.0')
        else:self.last_large_refresh=None
        for tag in ('section', 'coordinate', 'comment'):
            self.text.tag_remove(tag, '1.0', 'end')
        for pattern, tag in [(r'^\s*\[.+?\].*$', 'section'), (COORD.pattern, 'coordinate'), (r'^\s*(?://|;).*$', 'comment')]:
            for match in re.finditer(pattern, paint, re.M):
                self.text.tag_add(tag, f'{offset+1}.0+{match.start()}c', f'{offset+1}.0+{match.end()}c')
        section=''
        for number, line in enumerate(paint.splitlines(),offset+1):
            if line.strip().startswith('['):
                section=line.strip().split(']')[0][1:].upper()
            extension=SYNTAX_SECTIONS.get(section,'') if self.path and self.path.suffix.lower()=='.isc' else self.path.suffix.lower() if self.path else ''
            if extension in POINT_FIELDS:
                points=field_vertices(line,number,POINT_FIELDS[extension],self.references)
            elif extension=='.rw':
                points=field_vertices(line,number,7,self.references)+field_vertices(line,number,9,self.references)
            else:
                points=vertices(line,number)
            for vertex in points:
                self.text.tag_add('coordinate', f'{number}.{vertex.start}', f'{number}.{vertex.end}')
        self.highlight_general_syntax(paint,offset)
        self.highlight_colors(paint,offset)
        self.highlight_airports(paint)
        self.update_airport_hint()
        self.text.tag_remove('syntax_error','1.0','end')
        if self.path:
            for issue in self.check_file_syntax(self.path,value):
                if issue.severity=='error':self.text.tag_add('syntax_error',f'{issue.line}.{issue.start}',f'{issue.line}.{issue.end}')
        if self.path and self.path.suffix.lower() in ('.plf','.txt'):
            self.format_warning_text.set('PLF and TXT formats are not recommended. Use a supported sector format such as TFL or GEO.')
            self.format_warning_label.pack(fill='x',before=self.text_area)
        else:self.format_warning_label.pack_forget()
        self.text.tag_raise('syntax_error')
        self.text.tag_raise('selected')
        self.text.tag_raise('sel')
        self.update_problem_icons()
        self.render()

    def highlight_general_syntax(self,value,offset=0):
        tags=('syntax_text','syntax_number','syntax_identifier','syntax_keyword','syntax_file','syntax_separator')
        ranges={tag:[] for tag in tags}
        for tag in tags:
            self.text.tag_remove(tag,'1.0','end')
        def mark(tag,number,start,end):
            if end>start:
                ranges[tag].extend((f'{number}.{start}',f'{number}.{end}'))
        for number,raw in enumerate(value.splitlines(),offset+1):
            if not raw.strip() or raw.lstrip().startswith(('//',';','[')):
                continue
            line=raw.split('//',1)[0]
            fields=list(re.finditer(r'([^;=]*)([;=]|$)',line))
            for index,match in enumerate(fields):
                token=match[1].strip()
                start=match.start(1)+len(match[1])-len(match[1].lstrip())
                end=match.end(1)-len(match[1])+len(match[1].rstrip())
                if token:
                    tag='syntax_number' if re.fullmatch(r'[+-]?\d+(?:[.,]\d+)?',token) else 'syntax_identifier' if index==0 else 'syntax_text'
                    mark(tag,number,start,end)
                if match[2]:
                    mark('syntax_separator',number,match.start(2),match.end(2))
            if fields:
                first=fields[0][1].strip()
                if first.upper() in ('F','L','T','STATIC'):
                    mark('syntax_keyword',number,fields[0].start(1),fields[0].end(1))
                if first.upper()=='F' and len(fields)>1:
                    mark('syntax_file',number,fields[1].start(1),fields[1].end(1))
            for match in re.finditer(r'//.*$',raw):
                self.text.tag_add('comment',f'{number}.{match.start()}',f'{number}.{match.end()}')
        for tag,positions in ranges.items():
            for start in range(0,len(positions),1000):
                self.text.tag_add(tag,*positions[start:start+1000])
            self.text.tag_raise(tag)
        # Coordinates and comments override generic numbers and textual fields.
        for tag in ('coordinate','section','comment'):
            self.text.tag_raise(tag)

    def highlight_colors(self, value,offset=0):
        for tag in self.color_tags:
            self.text.tag_delete(tag)
        self.color_tags.clear()
        for match in COLOR_TOKEN.finditer(value):
            color = text_color(match[0])
            if color is None:
                continue
            tag = 'color_'+color[1:]
            if tag not in self.color_tags:
                rgb = [int(color[i:i+2], 16)/255 for i in (1, 3, 5)]
                linear = [v/12.92 if v <= .04045 else ((v+.055)/1.055)**2.4 for v in rgb]
                luminance = sum(v*w for v,w in zip(linear, (.2126, .7152, .0722)))
                foreground = '#000000' if luminance > .179 else '#ffffff'
                self.text.tag_configure(tag, background=color, foreground=foreground)
                self.color_tags.add(tag)
            self.text.tag_add(tag, f'{offset+1}.0+{match.start()}c', f'{offset+1}.0+{match.end()}c')
        self.text.tag_raise('selected')

    def show_coordinate_converter(self,geo=False):
        from converter import convert_coordinates,geo_to_tfl,tfl_to_geo,parse_coordinate_input
        reverse=geo=='tfl'
        window=self.create_dialog()
        window.title(('TFL → GEO' if reverse else 'GEO → TFL') if geo else self.tr('Coordinate converter'))
        window.transient(self.root)
        window.geometry('1160x650')
        window.minsize(520,420)
        split=ttk.Panedwindow(window,orient='horizontal')
        split.pack(fill='both',expand=True)
        panel=ttk.Frame(split,padding=12)
        split.add(panel,weight=3)
        from converter_map import CoordinatePreview
        preview=CoordinatePreview(split,self.tr)
        split.add(preview,weight=2)
        panel.columnconfigure(0,weight=1)
        panel.rowconfigure(3,weight=1)
        panel.rowconfigure(6,weight=1)
        options=ttk.Frame(panel)
        options.grid(row=0,column=0,sticky='ew')
        ttk.Label(options,text=self.tr('Source system')).pack(side='left')
        system=tk.StringVar(value=self.tr('Choose system'))
        choice=ttk.Combobox(options,textvariable=system,values=[self.tr('Choose system'),'WGS-84','ПЗ-90.11'],state='readonly',width=16)
        choice.pack(side='left',padx=8)
        ttk.Label(options,text=self.tr('Ellipsoidal height (m)')).pack(side='left')
        height=tk.StringVar(value='0')
        height_entry=ttk.Entry(options,textvariable=height,width=9,state='disabled')
        height_entry.pack(side='left',padx=8)
        choice.bind('<<ComboboxSelected>>',lambda e:height_entry.configure(state='normal' if system.get()=='ПЗ-90.11' else 'disabled'))
        default_color=tk.StringVar(value='APRON')
        if geo:
            for child in options.winfo_children():child.pack_forget()
            if not reverse:
                ttk.Label(options,text=self.tr('Default polygon colour')).pack(side='left')
                from diagnostics import STANDARD_COLORS
                ttk.Combobox(options,textvariable=default_color,values=sorted(STANDARD_COLORS|set(self.defined_colors)),width=20).pack(side='left',padx=8)
        hint=('TFL polygons become closed GEO contours.' if reverse else 'GEO segments are joined into polygons; comments and colour changes separate chains.') if geo else 'One pair per line: latitude; longitude. Decimal degrees or DMS.'
        ttk.Label(panel,text=self.tr(hint),wraplength=710).grid(row=1,column=0,sticky='w',pady=6)
        ttk.Label(panel,text=self.tr('Input coordinates')).grid(row=2,column=0,sticky='w')
        source_text=tk.Text(panel,wrap='none',height=7,undo=True,background='#111111',foreground='#d6d6d6',insertbackground='white')
        source_text.grid(row=3,column=0,sticky='nsew')
        ranges=self.text.tag_ranges('sel')
        if ranges:source_text.insert('1.0',self.text.get(*ranges))
        actions=ttk.Frame(panel)
        actions.grid(row=4,column=0,sticky='ew',pady=8)
        ttk.Label(panel,text=('GEO' if reverse else 'TFL') if geo else self.tr('Aurora coordinates')).grid(row=5,column=0,sticky='w')
        output=tk.Text(panel,wrap='none',height=7,state='disabled',background='#111111',foreground='#d6d6d6')
        output.grid(row=6,column=0,sticky='nsew')
        detected=tk.StringVar(value=self.tr('Format is detected automatically; choose the source datum.'))
        ttk.Label(panel,textvariable=detected,wraplength=620).grid(row=8,column=0,sticky='w',pady=5)
        def convert(show_errors=True):
            output.configure(state='normal');output.delete('1.0','end');output.configure(state='disabled')
            preview.set_points([])
            try:
                if reverse:
                    result=tfl_to_geo(source_text.get('1.0','end-1c'))
                elif geo:
                    result=geo_to_tfl(source_text.get('1.0','end-1c'),default_color.get().strip() or 'APRON')
                else:
                    _,format_name=parse_coordinate_input(source_text.get('1.0','end-1c'))
                    detected.set(self.tr('Detected format:')+' '+format_name)
                    if system.get() not in ('WGS-84','ПЗ-90.11'):
                        raise ValueError(self.tr('Choose WGS-84 or PZ-90.11: the datum cannot be inferred from numbers alone.'))
                    result=convert_coordinates(source_text.get('1.0','end-1c'),
                        'PZ90.11' if system.get()=='ПЗ-90.11' else 'WGS84',
                        float(height.get().replace(',','.')) if system.get()=='ПЗ-90.11' else 0)
            except ValueError as error:
                detected.set(str(error))
                if show_errors:messagebox.showerror(self.tr('Coordinate converter'),str(error),parent=window)
                return
            output.configure(state='normal');output.insert('1.0',result);output.configure(state='disabled')
            if geo:
                shapes=map_geometry(result,'preview.geo' if reverse else 'preview.tfl',colors={**self.scheme_colors,**self.defined_colors})
                points=[(v.x,v.y) for shape in shapes for v in shape.vertices]
            else:points,_=parse_coordinate_input(result)
            preview.set_points(points)
            detected.set(detected.get()+' · '+self.tr('Points:')+' '+str(len(points)))
        pending_conversion=[None]
        def schedule_conversion(event=None):
            if pending_conversion[0] is not None:window.after_cancel(pending_conversion[0])
            def run():
                pending_conversion[0]=None
                if source_text.get('1.0','end-1c').strip():convert(False)
                else:
                    output.configure(state='normal');output.delete('1.0','end');output.configure(state='disabled')
                    preview.set_points([])
            pending_conversion[0]=window.after(400,run)
        def input_changed(event=None):
            if not source_text.edit_modified():return
            source_text.edit_modified(False)
            schedule_conversion()
        source_text.bind('<<Modified>>',input_changed)
        choice.bind('<<ComboboxSelected>>',schedule_conversion,add='+')
        height_entry.bind('<KeyRelease>',schedule_conversion)
        def cleanup(event):
            if event.widget is window and pending_conversion[0] is not None:
                window.after_cancel(pending_conversion[0]);pending_conversion[0]=None
        window.bind('<Destroy>',cleanup,add='+')
        def copy_result():
            value=output.get('1.0','end-1c')
            if value:self.root.clipboard_clear();self.root.clipboard_append(value)
        def insert_result():
            value=output.get('1.0','end-1c')
            if not value:return
            self.text.edit_separator()
            selection=self.text.tag_ranges('sel')
            separators=self.text.cget('autoseparators')
            self.text.configure(autoseparators=False)
            try:
                if selection:
                    index=str(selection[0]);self.text.delete(*selection)
                else:index=self.text.index('insert')
                self.text.insert(index,value)
            finally:self.text.configure(autoseparators=separators)
            self.text.edit_separator()
            self.changed()
            window.destroy()
            self.text.focus_set()
        for label,command in [('Convert',convert),('Copy result',copy_result),('Insert into editor',insert_result)]:
            ttk.Button(actions,text=self.tr(label),command=command).pack(side='left',padx=3)
        if not geo:
            ttk.Label(panel,text=self.tr('PZ-90.11 → WGS-84 (G1150): no epoch correction; height defaults to 0 m.'),wraplength=710).grid(row=7,column=0,sticky='w',pady=8)
        source_text.focus_set()

    def find(self):
        query = simpledialog.askstring(self.tr('Search'), self.tr('Search text:'))
        if not query:
            return
        start = self.text.search(query, 'insert+1c', stopindex='end', nocase=True) or self.text.search(query, '1.0', stopindex='end', nocase=True)
        if start:
            self.text.tag_remove('selected', '1.0', 'end')
            self.text.tag_add('selected', start, f'{start}+{len(query)}c')
            self.text.mark_set('insert', start)
            self.text.see(start)
        else:
            messagebox.showinfo(self.tr('Search'), self.tr('No matches found'))

    def find_replace(self,selection_only=False):
        title=self.tr('Find and replace in selection' if selection_only else 'Find and replace')
        if selection_only:
            ranges=self.text.tag_ranges('sel')
            if not ranges:
                messagebox.showinfo(title,self.tr('Select text in the editor first.'),parent=self.root)
                return
            first,last=map(str,ranges)
        else:
            first,last='1.0','end-1c'
        query=simpledialog.askstring(title,self.tr('Search text:'),parent=self.root)
        if not query:return
        replacement=simpledialog.askstring(title,self.tr('Replace with:'),parent=self.root)
        if replacement is None:return
        count=self.replace_text(query,replacement,first,last,selection_only)
        self.status.set(self.tr('Replacements:')+' '+str(count))
        if not count:messagebox.showinfo(title,self.tr('No matches found'),parent=self.root)

    def replace_text(self,query,replacement,first='1.0',last='end-1c',select_result=False):
        if not query:return 0
        first=self.text.index(first)
        source=self.text.get(first,last)
        replacement=self.allowed_text(replacement)
        # Literal, case-insensitive search, matching the Find command.
        result,count=re.subn(re.escape(query),lambda match:replacement,source,flags=re.IGNORECASE)
        if not count:return 0
        self.text.edit_separator()
        separators=self.text.cget('autoseparators')
        self.text.configure(autoseparators=False)
        try:
            self.text.delete(first,last)
            self.text.insert(first,result)
        finally:
            self.text.configure(autoseparators=separators)
        self.text.edit_separator()
        self.text.tag_remove('selected','1.0','end')
        if select_result:
            self.text.tag_remove('sel','1.0','end')
            self.text.tag_add('sel',first,f'{first}+{len(result)}c')
        self.text.mark_set('insert',first)
        self.text.see(first)
        self.text.focus_set()
        self.changed()
        return count

    def validate(self):
        self.syntax_cache.pop(self.path, None)
        self.refresh()
        self.show_problems()

    def validate_sector(self):
        self.syntax_cache.clear()
        self.refresh()
        self.refresh_project_tree()
        self.show_problems(sector=True)

    def add_fix(self):
        name = simpledialog.askstring(self.tr('FIX'), self.tr('Point name:'))
        if not name:
            return
        if not re.fullmatch(r'[A-Za-z0-9_-]+', name):
            messagebox.showerror(self.tr('FIX'), self.tr('Use Latin letters, digits, _ or -.'))
            return
        lat = simpledialog.askstring(self.tr('FIX'), self.tr('Latitude: 55.5, N055.30.00.000 or 55°30′00″N:'))
        lon = simpledialog.askstring(self.tr('FIX'), self.tr('Longitude: 37.5, E037.30.00.000 or 37°30′00″E:')) if lat else None
        if not lon:
            return
        try:
            coordinate(lat.upper()); coordinate(lon.upper())
            if abs(coordinate(lat)) > 90:
                raise ValueError('Latitude out of range')
            if parse_coordinate(lat)[1] == 'lon' or parse_coordinate(lon)[1] == 'lat':
                raise ValueError('Latitude and longitude are reversed')
        except ValueError as error:
            messagebox.showerror(self.tr('FIX'), self.tr(str(error)))
            return
        value = self.content()
        if self.path and self.path.suffix.lower() == '.fix':
            index = 'end-1c'
        else:
            section = re.search(r'^\[FIXES\]\s*$', value, re.M | re.I)
            if not section:
                messagebox.showerror(self.tr('FIX'), self.tr('Open a .fix file or create a [FIXES] section.'))
                return
            following = re.search(r'^\[', value[section.end():], re.M)
            offset = section.end() + following.start() if following else len(value)
            index = f'1.0+{offset}c'
        self.text.insert(index, f'\n{name.upper()};{lat.upper()};{lon.upper()};1;0;\n')

    def change_map_mode(self):
        if self.map_mode.get()=='edit':
            if self.map_edit is None:
                try:
                    from map_edit import EditMap
                    self.map_edit=EditMap(self,self.map_parent)
                except ImportError:
                    messagebox.showerror(self.tr('Edit'),self.tr('Install Pillow to enable satellite editing: python -m pip install Pillow'))
                    self.map_mode.set('view')
                    return
                self.capture_ui_text()
            self.canvas.pack_forget()
            self.map_edit.enter()
        else:
            if self.map_edit:
                self.map_edit.active=False
                self.map_edit.frame.pack_forget()
            self.canvas.pack(fill='both',expand=True)
            self.last_map_scene=None
            self.render()

    def polygon_visible(self, path, shape):
        return not (shape.polygon and shape.fill_token in
                    getattr(self, 'hidden_polygon_colors', {}).get(path, set()))

    def update_polygon_filter(self, canvas):
        path = self.path
        if not hasattr(self, 'hidden_polygon_colors'):
            self.hidden_polygon_colors = {}
            self.polygon_filter_panels = {}
            self.polygon_filter_collapsed = False
        panel = self.polygon_filter_panels.get(canvas)
        if panel is None:
            panel = ttk.Frame(canvas, padding=6, relief='solid', borderwidth=1)
            panel.signature = None
            self.polygon_filter_panels[canvas] = panel
        if not path or path.suffix.lower() != '.tfl':
            panel.place_forget()
            return
        text = self.text.get('1.0', 'end-1c')
        source = (path, text, tuple(self.scheme_colors.items()), tuple(self.defined_colors.items()))
        if getattr(panel, 'source', None) != source:
            shapes = map_geometry(text, path, self.references,
                                  {**self.scheme_colors, **self.defined_colors})
            panel.colors = {shape.fill_token: shape.fill or shape.outline or '#808080'
                            for shape in shapes if shape.polygon}
            panel.source = source
        colors = panel.colors
        signature = (path, tuple(colors.items()), self.polygon_filter_collapsed,
                     frozenset(self.hidden_polygon_colors.get(path, set())), self.language.code)
        if panel.signature != signature:
            for child in panel.winfo_children():
                child.destroy()
            panel.signature = signature
            def collapse():
                self.polygon_filter_collapsed = not self.polygon_filter_collapsed
                self.render()
            ttk.Button(panel, text=('+ ' if self.polygon_filter_collapsed else '− ') +
                       self.tr('Polygon colours'), command=collapse).pack(fill='x')
            if not self.polygon_filter_collapsed:
                for token, color in colors.items():
                    row = ttk.Frame(panel)
                    row.pack(fill='x')
                    tk.Label(row, background=color, width=2).pack(side='left', padx=3)
                    visible = tk.BooleanVar(value=token not in self.hidden_polygon_colors.get(path, set()))
                    def toggle(token=token, visible=visible, path=path):
                        hidden = self.hidden_polygon_colors.setdefault(path, set())
                        if visible.get():
                            hidden.discard(token)
                        else:
                            hidden.add(token)
                        if self.map_edit and self.map_edit.selected and self.map_edit.selected[0] == path:
                            self.map_edit.selected = None
                        self.last_map_scene = None
                        self.render()
                    button = ttk.Checkbutton(row, text=token, variable=visible, command=toggle)
                    button.variable = visible
                    button.pack(side='left')
        panel.place(x=10, y=10)
        panel.lift()

    def render(self):
        if self.map_edit is not None and self.map_edit.active:
            self.map_edit.redraw()
            return
        if self.zoom_timer is not None:
            self.root.after_cancel(self.zoom_timer)
            self.zoom_timer=None
            self.zoom_base=None
        if self.render_timer is not None:
            self.root.after_cancel(self.render_timer)
            self.render_timer = None
        self.remember_active_layer()
        self.update_polygon_filter(self.canvas)
        palette = ('#5bbdb1', '#70c9ff', '#edbd70', '#d18ce0', '#e78080', '#a9cf73')
        rows = []
        for index, (path, layer) in enumerate(self.layers.items()):
            if layer['visible']:
                mode = self.display_modes.get(path, 'auto')
                cached = self.geometry_cache.get(path)
                if cached is None or cached[0] != layer['text'] or cached[1] != mode:
                    colors={**self.scheme_colors,**self.defined_colors}
                    cached = (layer['text'], mode, display_geometry(layer['text'], path, mode, self.references, colors), layer['text'].splitlines())
                    self.geometry_cache[path] = cached
                rows.extend((path, shape, palette[index % len(palette)])
                            for shape in cached[2] if self.polygon_visible(path, shape))
        for path in list(self.geometry_cache):
            if path not in self.layers:
                del self.geometry_cache[path]
        if not rows:
            if self.marker_timer is not None:
                self.root.after_cancel(self.marker_timer)
                self.marker_timer = None
            self.last_map_scene = None
            self.canvas.delete('all')
            self.map_sources = {}
            self.point_sources = {}
            self.canvas.create_text(20, 30, anchor='nw', fill='#909090', text=self.tr('No coordinates in visible layers'))
            self.canvas.configure(scrollregion=(0, 0, 0, 0))
            return
        width, height = max(100, self.canvas.winfo_width()), max(100, self.canvas.winfo_height())
        if self.map_view is None:
            points = [v for _, shape, _ in rows for v in shape.vertices]
            factor = max(.01, math.cos(math.radians(sum(p.y for p in points) / len(points))))
            xs, ys = [p.x * factor for p in points], [p.y for p in points]
            scale = min((width - 60) / max(max(xs) - min(xs), .001), (height - 60) / max(max(ys) - min(ys), .001))
            self.map_view = (factor, scale, 30-min(xs)*scale, height-30+min(ys)*scale)
            self.canvas.xview_moveto(0)
            self.canvas.yview_moveto(0)
            if max(xs)-min(xs) > 1 or max(ys)-min(ys) > 1:
                self.status.set('These files contain distant areas. Place the cursor on coordinates and use Zoom to coordinate.')
        factor, scale, ox, oy = self.map_view
        scene=(tuple((path,id(self.geometry_cache[path]),layer['visible']) for path,layer in self.layers.items()),
               self.map_view,width,height,self.canvas.canvasx(0),self.canvas.canvasy(0),self.show_vertices.get())
        if scene==self.last_map_scene:
            return
        self.last_map_scene=scene
        if self.marker_timer is not None:
            self.root.after_cancel(self.marker_timer)
            self.marker_timer=None
        self.canvas.delete('all')
        self.map_sources={}
        self.point_sources={}
        markers = []
        track_labels = []
        label_lines = {path: self.geometry_cache[path][3] for path, layer in self.layers.items()
                       if path.suffix.lower() in POINT_FIELDS and layer['visible']}
        # All filled surfaces must be below lines, across every layer.
        ordered_rows = sorted(rows, key=lambda row: not row[1].polygon)
        left, top = self.canvas.canvasx(0)-150, self.canvas.canvasy(0)-150
        right, bottom = left+width+300, top+height+300
        for index, (path, shape, color) in enumerate(ordered_rows):
            role=SCHEME_ROLES.get(shape.role or path.suffix.lower(),'')
            color=shape.outline or self.scheme_colors.get(role,self.scheme_colors.get('DEFA',color))
            label_key={'GATES':'GATES','TAXILABELS':'TAXILABELS','ELEV_ALL':'ELEV_LBL','MRVA':'MRVALABEL'}.get(role,role+'LABEL')
            label_color=self.scheme_colors.get(label_key,color)
            tag = f'geometry{index}'
            self.map_sources[tag] = (path, shape.vertices[0].line)
            xy = [(v.x * factor * scale + ox, -v.y * scale + oy) for v in shape.vertices]
            if all(x < left for x,y in xy) or all(x > right for x,y in xy) or all(y < top for x,y in xy) or all(y > bottom for x,y in xy):
                continue
            flat = [value for pair in xy for value in pair]
            if shape.label:
                x,y=xy[0]
                track_labels.append((path,shape.vertices[0],x,y,label_color,shape.label,shape.font_size))
                continue
            if shape.polygon and len(xy) >= 3:
                self.canvas.create_polygon(*flat, fill=(shape.fill or color) if shape.filled else '',
                                           outline=shape.outline or color, width=max(1, shape.width), tags=(tag,))
            elif len(xy) >= 2:
                self.canvas.create_line(*flat, fill=shape.outline or color, width=max(1, shape.width), tags=(tag,))
            markers.extend((path, vertex, x, y, color, shape.caption,label_color) for vertex, (x, y) in zip(shape.vertices, xy)
                           if left <= x <= right and top <= y <= bottom
                           and (self.show_vertices.get() or (len(shape.vertices)==1 and not shape.polygon)))
        def draw_markers(start=0):
            self.marker_timer = None
            for path, vertex, x, y, color, caption,label_color in markers[start:start+1000]:
                if len(markers)>2000:
                    if color not in self.point_sprites:
                        sprite=tk.PhotoImage(master=self.root,width=6,height=6)
                        for sy in range(6):
                            for sx in range(6):
                                distance=(sx-2.5)**2+(sy-2.5)**2
                                if distance<=6.25:
                                    sprite.put(color if distance<=2.25 else '#e2e2e2',(sx,sy))
                        self.point_sprites[color]=sprite
                    item=self.canvas.create_image(x,y,image=self.point_sprites[color],tags=('vertex',))
                else:
                    item = self.canvas.create_oval(x-2, y-2, x+2, y+2, fill=color, outline='#e2e2e2', tags=('vertex',))
                self.point_sources[item] = (path, vertex)
                if caption or (path and Path(path).suffix.lower() in POINT_FIELDS):
                    label = caption or point_label(label_lines[path][vertex.line-1], vertex)
                    item = self.canvas.create_text(x+6, y-6, text=label, anchor='sw', fill=label_color,
                                                   font=('Segoe UI', 9), tags=('point_label',))
                    self.point_sources[item] = (path, vertex)
            if start+1000 < len(markers):
                self.marker_timer = self.root.after(1, lambda: draw_markers(start+1000))
            self.canvas.tag_raise('track_label')
        draw_markers()
        for path,vertex,x,y,color,label,font_size in track_labels:
            item=self.canvas.create_text(x,y,text=label,anchor='center',fill=color,
                                         font=('Segoe UI',font_size),tags=('track_label',))
            self.point_sources[item]=(path,vertex)
        self.canvas.configure(scrollregion=(0, 0, width, height))

    def request_render(self):
        if self.render_timer is None:
            self.render_timer = self.root.after(20, self.render)

    def fit_map(self):
        if self.map_edit is not None and self.map_edit.active:
            self.map_edit.fit()
            return
        self.map_view = None
        self.render()

    def focus_coordinate(self,vertex=None):
        if self.path not in self.layers or not self.layers[self.path]['visible']:
            self.status.set('Add the current file to map layers and enable its visibility.')
            return
        number, column = map(int, self.text.index('insert').split('.'))
        if vertex is None:
            points = vertices(self.text.get(f'{number}.0', f'{number}.end'), number)
            if not points:
                self.status.set('Place the cursor on a coordinate line in the editor.')
                return
            vertex = min(points, key=lambda v: 0 if v.start <= column <= v.end else min(abs(column-v.start), abs(column-v.end)))
        if self.map_edit is not None and self.map_edit.active:
            from map_edit import world
            self.map_edit.zoom=17
            self.map_edit.center=world(vertex.x,vertex.y,17,self.map_edit.current_provider=='Yandex')
            self.map_edit.redraw()
            return
        factor = max(.01, math.cos(math.radians(vertex.y)))
        width, height = max(100, self.canvas.winfo_width()), max(100, self.canvas.winfo_height())
        scale = min(width, height) / .02
        self.map_view = (factor, scale, width/2-vertex.x*factor*scale, height/2+vertex.y*scale)
        self.canvas.xview_moveto(0)
        self.canvas.yview_moveto(0)
        self.render()
        self.status.set(f'Zoomed to: {vertex.literal} · line {number}')

    def zoom(self, event):
        if self.map_view is None:
            return
        x, y = self.canvas.canvasx(event.x), self.canvas.canvasy(event.y)
        multiplier = 1.2 if event.delta > 0 else 1/1.2
        factor, scale, ox, oy = self.map_view
        if self.zoom_timer is None:
            self.zoom_base=self.map_view
        self.map_view = (factor, scale*multiplier, x+(ox-x)*multiplier, y+(oy-y)*multiplier)
        # Coalesce wheel bursts into one native transform per frame.
        if self.zoom_timer is None:
            self.zoom_timer=self.root.after(16,self.paint_zoom)
        if self.marker_timer is not None:
            self.root.after_cancel(self.marker_timer)
            self.marker_timer=None
        if self.render_timer is not None:
            self.root.after_cancel(self.render_timer)
        self.render_timer=self.root.after(120,self.render)

    def paint_zoom(self):
        self.zoom_timer=None
        base=self.zoom_base
        self.zoom_base=None
        if base is None or self.map_view is None:
            return
        _,old_scale,old_x,old_y=base
        _,scale,x,y=self.map_view
        ratio=scale/old_scale
        dx,dy=x-old_x*ratio,y-old_y*ratio
        if abs(ratio-1)<1e-12:
            self.canvas.move('all',dx,dy)
        else:
            self.canvas.scale('all',dx/(1-ratio),dy/(1-ratio),ratio,ratio)

    def map_press(self, event):
        self.press_position = (event.x, event.y)
        self.canvas.scan_mark(event.x, event.y)

    def map_release(self, event):
        start = getattr(self, 'press_position', (event.x, event.y))
        if math.hypot(event.x - start[0], event.y - start[1]) <= 4:
            self.select_geometry(event)
        else:
            self.render()

    def select_geometry(self, event):
        x, y = self.canvas.canvasx(event.x), self.canvas.canvasy(event.y)
        candidates = []
        for item in self.canvas.find_overlapping(x-9, y-9, x+9, y+9):
            if item in self.point_sources:
                if self.canvas.type(item) == 'text':
                    bounds = self.canvas.bbox(item)
                    distance = math.hypot(max(bounds[0]-x, 0, x-bounds[2]), max(bounds[1]-y, 0, y-bounds[3]))
                else:
                    bounds = self.canvas.coords(item)
                    if self.canvas.type(item)=='image':
                        distance=math.hypot(bounds[0]-x,bounds[1]-y)
                    else:
                        distance = math.hypot((bounds[0]+bounds[2])/2-x, (bounds[1]+bounds[3])/2-y)
                if distance <= 9:
                    path, vertex = self.point_sources[item]
                    candidates.append((distance, path != self.path, -item, path, vertex))
        if not candidates:
            return
        _, _, _, path, vertex = min(candidates, key=lambda entry: entry[:3])
        if path != self.path:
            if not self.load(path, preserve_view=True):
                return
        # Resolve against current text in case a layer changed on disk or edits
        # have not yet reached the delayed redraw.
        value = self.content()
        line = value.splitlines()
        current = vertices(line[vertex.line-1], vertex.line) if vertex.line <= len(line) else []
        matches = [v for v in current if v.literal == vertex.literal]
        if not matches:
            matches = [v for shape in display_geometry(value, self.path, self.display_modes.get(self.path,'auto'), self.references, self.defined_colors)
                       for v in shape.vertices if v.literal == vertex.literal]
        if not matches:
            self.status.set('The coordinate changed; the map was refreshed. Select the point again.')
            self.render()
            return
        vertex = min(matches, key=lambda v: (abs(v.line-vertex.line), abs(v.start-vertex.start)))
        start, end = f'{vertex.line}.{vertex.start}', f'{vertex.line}.{vertex.end}'
        self.text.tag_remove('selected', '1.0', 'end')
        self.text.tag_add('selected', start, end)
        self.text.mark_set('insert', start)
        self.text.see(start)
        self.text.focus_set()
        self.status.set(f'{self.path or "New file"} · line {vertex.line} · {vertex.literal}')

    def close(self):
        if self.guard():
            self.root.destroy()

if __name__ == '__main__':
    configure_taskbar_identity()
    root = tk.Tk()
    Editor(root)
    root.mainloop()
