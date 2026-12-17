"""Editing schemas from IVAO's Aurora Sectorfile Creation Manual.

Source: https://wiki.ivao.aero/en/home/devops/manuals/SectorFile_Definition
Templates are explicit insert actions, never automatic file changes.
"""
from dataclasses import dataclass
from pathlib import Path
import re

@dataclass(frozen=True)
class Hint:
    fields: tuple
    format: str
    example: str
    index: int = 0
    note: str = ''
    note_ru: str = ''

def schema(spec, example, index=0, note='', note_ru=''):
    # name, Russian name, English help, Russian help
    return Hint(tuple(spec), ';'.join(field[0] for field in spec)+';',example,index,note,note_ru)

LAT=('Latitude','Широта','DMS, decimal degrees, or a reference point','DMS, десятичные градусы или опорная точка')
LON=('Longitude','Долгота','DMS, decimal degrees, or a reference point','DMS, десятичные градусы или опорная точка')
ID=('ID','Название','identifier or group name','идентификатор или название группы')
ICAO=('ICAO','ICAO','4-character airport identifier','4-символьный код аэродрома')
ALT=('Elevation','Высота аэродрома','feet; empty or 0 allowed','футы; допускается пустое поле или 0')
TA=('TransitionAltitude','Высота перехода','feet; empty or 0 allowed','футы; допускается пустое поле или 0')
COLOR=('Colour','Цвет','HEX, %R:G:B, or a defined colour name','HEX, %R:G:B или имя цвета из DEFINE')
TEXT=('Text','Текст','display text','отображаемый текст')
SIZE=('FontSize','Размер шрифта','optional font size','необязательный размер шрифта')
TYPE=('Type','Тип','type code','код типа')
BASE={
 'AIRPORT':schema([ICAO,ALT,TA,LAT,LON,('Name','Название аэродрома','required; up to 50 characters','обязательно; до 50 символов'),
    ('[Hide]','[Скрытие]','optional: 1 = Hide, 2 = Show','необязательно: 1 = скрыть, 2 = показать'),
    ('[Type]','[Тип]','0 Airport, 1 Helipad, 2 Military, 3 Private, 4 Uncontrolled','0 аэродром, 1 вертодром, 2 военный, 3 частный, 4 неконтролируемый')],
    'XXXX;0;0;N055.00.00.000;E037.00.00.000;Airport name;2;0;'),
 'FIXES':schema([ID,LAT,LON,('Type','Тип','0 Enroute, 1 Terminal, 2 Both, 3 Hidden','0 маршрутная, 1 аэродромная, 2 оба, 3 скрытая'),
    ('Boundary','Граница','0 Off, 1 On','0 выкл., 1 вкл.'),('[Hold]','[Ожидание]','optional holding name','необязательное название зоны ожидания')],
    'FIX01;N055.00.00.000;E037.00.00.000;0;0;'),
 'NDB':schema([ID,('Frequency','Частота','frequency in kHz','частота в кГц'),LAT,LON,
    ('[Visibility]','[Видимость]','0 Show, 1 Hide','0 показать, 1 скрыть')],'NDB;351.000;N055.00.00.000;E037.00.00.000;0;'),
 'VOR':schema([ID,('Frequency','Частота','published VOR frequency','опубликованная частота VOR'),LAT,LON,
    ('[Visibility]','[Видимость]','0 Show, 1 Hide','0 показать, 1 скрыть'),
    ('[Type]','[Тип]','0 VOR, 1 VORDME, 2 VORTACAN, 3 TACAN, 4 DME','0 VOR, 1 VORDME, 2 VORTACAN, 3 TACAN, 4 DME'),
    ('[TACAN]','[TACAN]','optional channel','необязательный канал'),('[Hold]','[Ожидание]','optional holding name','название зоны ожидания')],
    'VOR;113.800;N055.00.00.000;E037.00.00.000;0;0;;'),
 'GATES':schema([ID,ICAO,LAT,LON,('[Type]','[Тип]','L Light, M Medium, H Heavy, S Super, G General aviation','L лёгкий, M средний, H тяжёлый, S сверхтяжёлый, G общая авиация'),
    ('[Slots]','[Фильтры]','t_ aircraft, c_ callsign, d_ departure, w_ cargo','t_ тип, c_ позывной, d_ вылет, w_ грузовой')],
    'A1;XXXX;N055.00.00.000;E037.00.00.000;M;'),
 'TAXIWAY':schema([ID,ICAO,LAT,LON],'A;XXXX;N055.00.00.000;E037.00.00.000;'),
 'ELEVATION':schema([ID,LAT,LON,('Elevation','Высота','terrain elevation in feet','высота рельефа в футах'),TEXT],
    'AREA;55.000000;37.000000;1000;1000ft;'),
 'VFRFIX':schema([ID,('Altitude','Высота','feet or altitude range','футы или диапазон высот'),LAT,LON,
    ('[Type]','[Тип]','0 Mandatory, 1 VFR, 2 Heli, 3 Area','0 обязательная, 1 VFR, 2 вертолётная, 3 зона')],
    'POINT;2500-4000;N055.00.00.000;E037.00.00.000;1;'),
 'RUNWAY':schema([ICAO,('Runway1','ВПП 1','primary runway number','номер основной ВПП'),('Runway2','ВПП 2','opposite runway number','номер обратной ВПП'),
    ('Elevation1','Высота 1','feet','футы'),('Elevation2','Высота 2','feet','футы'),('Track1','Курс 1','magnetic degrees','магнитные градусы'),('Track2','Курс 2','magnetic degrees','магнитные градусы'),
    ('Latitude1','Широта 1',LAT[2],LAT[3]),('Longitude1','Долгота 1',LON[2],LON[3]),('Latitude2','Широта 2',LAT[2],LAT[3]),('Longitude2','Долгота 2',LON[2],LON[3])],
    'XXXX;09;27;0;0;090;270;N055.00.00.000;E037.00.00.000;N055.00.00.000;E037.01.00.000;'),
 'GEO':schema([('Latitude1','Широта начала',LAT[2],LAT[3]),('Longitude1','Долгота начала',LON[2],LON[3]),('Latitude2','Широта конца',LAT[2],LAT[3]),('Longitude2','Долгота конца',LON[2],LON[3]),COLOR],
    'N055.00.00.000;E037.00.00.000;N055.01.00.000;E037.01.00.000;COAST;'),
 'DEFINE':schema([ID,COLOR],'MY_COLOUR;#808080;'),
 'ATC':schema([('Position','Позиция','ICAO_SUFFIX callsign','позывной ICAO_SUFFIX'),('Frequency','Частота','3 digits + 3 decimals','3 цифры + 3 после точки'),
    ('[Transfers]','[Передачи]','include callsigns, then -excluded callsigns','позывные, затем исключения с -'),('[Profile]','[Профиль]','.cpr file path','путь к .cpr'),
    ('[ATIS]','[ATIS]','.atis file path','путь к .atis'),('[BlockCPDLC]','[Блокировать CPDLC]','1 block, 0 allow','1 блокировать, 0 разрешить'),
    ('[LOA]','[LOA]','.loa file path','путь к .loa'),('[DAtis]','[DAtis]','digital ATIS file path','путь к цифровому ATIS')],
    'XXXX_TWR;118.000;;;;0;;'),
 'LOA':schema([('NextATC','Следующая позиция','next ATC callsign','позывной следующей позиции'),('Origin','Вылет','departure airport filter','фильтр аэродрома вылета'),
    ('Destination','Назначение','arrival airport filter','фильтр аэродрома прилёта'),('Waypoint','Точка','waypoint identifiers','идентификаторы точек'),('Altitude','Высота','transfer flight level','эшелон передачи')],
    'XXXX_CTR;XXXX;YYYY;FIX01;110;'),
 'HOLDENR':schema([ID,LAT,LON,('[Info]','[Информация]','optional holding information','необязательная информация ожидания')],
    'HOLD;N055.00.00.000;E037.00.00.000;MHA FL100;'),
 'VFRROUTE':schema([('Group','Группа','new group starts a separate route','новая группа начинает отдельный маршрут'),LAT,LON,
    ('[Reserved]','[Резерв]','reserved field','резервное поле'),('[Military]','[Военный]','1 military, 0 civilian','1 военный, 0 гражданский')],
    '1;N055.00.00.000;E037.00.00.000;;0;'),
 'VFRRTEENR':schema([('Route','Маршрут','route name','название маршрута'),('Group','Группа','route group','группа маршрута'),LAT,LON],
    'ROUTE;1;N055.00.00.000;E037.00.00.000;'),
}
TRACK=schema([('T','T','T draws a track; L draws a label','T — линия, L — подпись'),ID,LAT,LON],
    'T;AREA;N055.00.00.000;E037.00.00.000;')
LABEL=schema([('L','L','label, separate from the boundary','подпись отдельно от границы'),ID,LAT,LON,SIZE],
    'L;AREA;N055.00.00.000;E037.00.00.000;12;')
MVA_LABEL=schema([LABEL.fields[0],ID,LAT,LON,TEXT,SIZE],
    'L;MVA;N055.00.00.000;E037.00.00.000;7500ft;12;')
POLYGON=schema([('Activation','Активация','STATIC or ATC callsigns','STATIC или позывные диспетчеров'),('FillColour','Заливка',COLOR[2],COLOR[3]),
    ('StrokeWidth','Ширина обводки','non-negative width','неотрицательная ширина'),('StrokeColour','Цвет обводки',COLOR[2],COLOR[3]),
    ('[Opacity]','[Прозрачность]','0 default, 1 use alpha','0 стандартно, 1 использовать альфу'),('[Filter]','[Фильтр]','COAST, RUNWAY, GATES, PIER, TAXIWAY, APRON, BUILDING','COAST, RUNWAY, GATES, PIER, TAXIWAY, APRON, BUILDING')],
    'STATIC;#808080;1;#ffffff;0;APRON;')
VERTEX=schema([LAT,LON],'N055.00.00.000;E037.00.00.000;')
PROCEDURE=schema([ICAO,('Runways','ВПП','runways separated by :','номера ВПП через :'),ID,LAT,LON,
    ('[Type]','[Тип]','SID: 0 SID, 1 transition; STAR: 0 STAR, 1 transition, 2 hold, 3 IAP, 4 FAP, 5 go-around','SID: 0 SID, 1 переход; STAR: 0 STAR, 1 переход, 2 ожидание, 3 IAP, 4 FAP, 5 уход'),
    ('[Transition]','[Переход]','navaid names','имена радиомаяков'),('[RNAV]','[RNAV]','1 RNAV','1 RNAV')],
    'XXXX;09;PROC1;N055.00.00.000;E037.00.00.000;0;;1;')
PROC_POINT=schema([LAT,LON,('[Info]','[Информация]','optional text; <br> starts a new path','необязательный текст; <br> начинает новый путь')],
    'N055.00.00.000;E037.00.00.000;')
REFERENCE=Hint((('File','Файл','relative file path; no trailing semicolon','относительный путь; без завершающей точки с запятой'),),
               'F;relative/path.ext','F;relative/path.ext')
INFO=(LAT,LON,('VerticalRatio','Вертикальный масштаб','normally 60','обычно 60'),
      ('HorizontalRatio','Горизонтальный масштаб','vertical ratio × cos(latitude)','вертикальный масштаб × cos(широты)'),
      ('MagneticVariation','Магнитное склонение','east positive, west negative','восток положительный, запад отрицательный'),
      ('Folders','Папки','Include search directories separated by ;','папки поиска в Include через ;'),
      ('QDMVariation','Склонение QDM','optional magnetic variation','необязательное магнитное склонение'))
EXTENSIONS={'.apt':'AIRPORT','.ap':'AIRPORT','.fix':'FIXES','.ndb':'NDB','.vor':'VOR','.gts':'GATES','.txi':'TAXIWAY',
    '.elev':'ELEVATION','.vfi':'VFRFIX','.rw':'RUNWAY','.def':'DEFINE','.atc':'ATC','.loa':'LOA','.hold':'HOLDENR',
    '.sid':'SID','.str':'STAR','.vrt':'VFRROUTE','.tfl':'FILLCOLOR','.fcl':'FILLCOLOR','.plf':'FILLCOLOR'}
for ext in ('.geo','.rwy','.txo','.txc','.stp','.apr','.pier','.bld','.danger','.restrict','.restricted','.prohibit','.prohibited'):
    EXTENSIONS[ext]='GEO'
for ext in ('.fir','.artcc','.hartcc','.lartcc','.airspace','.hairspace','.lairspace','.awl','.awh','.lairway','.hairway','.mva'):
    EXTENSIONS[ext]='MVA' if ext=='.mva' else 'AIRSPACE'
ALIASES={'AIRPORTS':'AIRPORT','VFRENR':'VFRFIX','ARTCC':'AIRSPACE','ARTCC HIGH':'AIRSPACE','ARTCC LOW':'AIRSPACE',
         'AIRSPACE HIGH':'AIRSPACE','AIRSPACE LOW':'AIRSPACE','HIGH AIRWAY':'AIRSPACE','LOW AIRWAY':'AIRSPACE'}

def editing_hint(path,text,line_number,column):
    if path is None:return None
    lines=text.split('\n')
    if not 1<=line_number<=len(lines):return None
    line=lines[line_number-1]
    prefix=line[:column]
    if prefix.strip().startswith(('//',';','[')):return None
    section=EXTENSIONS.get(Path(path).suffix.lower())
    start=0
    for i,value in enumerate(lines[:line_number]):
        match=re.match(r'^\s*\[([^\]]+)\]',value)
        if match:section=match[1].upper();start=i+1
    section=ALIASES.get(section,section)
    if prefix.lstrip().upper().startswith('F;'):
        return REFERENCE
    previous=[v.strip() for v in lines[start:line_number-1] if v.strip() and not v.strip().startswith(('//',';','F;'))]
    if section=='INFO':
        index=min(len(previous),6)
        return Hint((INFO[index],), 'Latitude\nLongitude\nVerticalRatio\nHorizontalRatio\nMagneticVariation\nFolders\n[QDMVariation]',
                    ('N055.00.00.000','E037.00.00.000','60','34.4146','0','MYSECTOR;MYSECTOR/Airports','0')[index])
    if section in ('COLORSCHEME','PROFILE','SYMBOLS','ATIS'):
        return REFERENCE
    if section=='AIRSPACE' or section=='MVA':
        selected=MVA_LABEL if section=='MVA' and prefix.lstrip().upper().startswith('L;') else LABEL if prefix.lstrip().upper().startswith('L;') else TRACK
    elif section=='FILLCOLOR':
        header=prefix.upper().startswith('STATIC') or (prefix and not re.match(r'^[NSEW]?\s*[+-]?\d',prefix,re.I) and ';' in prefix and len(prefix.split(';'))>2)
        selected=POLYGON if header or not previous else VERTEX
    elif section in ('SID','STAR'):
        selected=PROCEDURE if not previous or re.match(r'^\s*[A-Za-z]{4};\d',prefix) else PROC_POINT
    elif section=='VFRROUTE' and previous and previous[0].upper()=='[VFRRTEENR]':
        selected=BASE['VFRRTEENR']
    elif section in BASE:selected=BASE[section]
    elif Path(path).suffix.lower()=='.clr':
        return Hint((('Colour','Цвет','colour name, Delphi $BBGGRR, or HEX','имя цвета, Delphi $BBGGRR или HEX'),),
                    'SETTING=Colour','AIRCRAFT=clWhite')
    elif Path(path).suffix.lower() in ('.atis','.cpr','.sym'):
        extension=Path(path).suffix.lower()
        descriptions={
            '.atis':('ATIS structure is authored with the IVAO ATIS creator; no row schema is defined in the sector manual',
                     'Структура ATIS создаётся инструментом IVAO; построчный формат в руководстве сектора не задан','[ATIS]\nF;airport.atis'),
            '.cpr':('Aurora profile settings; only the reference syntax is defined in the sector manual',
                    'Настройки профиля Aurora; в руководстве задан только синтаксис ссылки','[PROFILE]\nF;profile.cpr'),
            '.sym':('Symbols are exported by the symbol matrix tool; reference this file from SYMBOLS',
                    'Символы экспортируются инструментом матрицы; подключите файл в SYMBOLS','[SYMBOLS]\nF;symbols.sym'),
        }
        en,ru,reference=descriptions[extension]
        return Hint((('Configuration file','Файл настроек',en,ru),),reference,'')
    else:return None
    return Hint(selected.fields,selected.format,selected.example,min(prefix.count(';'),len(selected.fields)-1),selected.note,selected.note_ru)
