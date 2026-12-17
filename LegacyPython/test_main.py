import unittest
import tkinter as tk
import tempfile
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch
import main
from sector import discover_sector
from diagnostics import check_syntax

POLYGON = ('STATIC;#134E31;1;#646464;\n'
           'N055.30.00.000;E037.30.00.000;\n'
           '// inside block\n'
           'N055.31.00.000;E037.30.00.000;\n'
           'N055.30.00.000;E037.31.00.000;\n'
           'STATIC;#ffffff;1;#ff0000;\n'
           '55.6;37.6;\n55.7;37.6;\n55.6;37.7;\n')

class GeometryTests(unittest.TestCase):
    def test_multiline_text_in_geo_and_tfl(self):
        from map_edit import text_geometry
        for polygon,suffix in [(True,'.tfl'),(False,'.geo')]:
            value=text_geometry('TEST\n\nТЕСТ',(37.5,55.5),20,polygon,'APRON')
            shapes=main.map_geometry(value,'text'+suffix)
            self.assertEqual(check_syntax(Path('text'+suffix),value),[])
            ys=[v.y for s in shapes for v in s.vertices]
            import math
            self.assertAlmostEqual((max(ys)-min(ys))*6371008.8*math.pi/180,76,delta=.1)
            if polygon:self.assertEqual(len(shapes),8)

    def test_geo_text_is_single_stroke(self):
        from map_edit import glyph_strokes,text_geometry
        from PIL import Image,ImageDraw
        mask=Image.new('L',(60,60));draw=ImageDraw.Draw(mask)
        draw.rectangle((5,5,54,12),fill=255);draw.rectangle((26,5,33,54),fill=255)
        strokes=glyph_strokes(mask)
        endpoints=[p for stroke in strokes for p in (stroke[0],stroke[-1])]
        self.assertTrue(any(p[0]<15 for p in endpoints))
        self.assertTrue(any(p[0]>45 for p in endpoints))
        self.assertTrue(any(p[1]>45 for p in endpoints))
        self.assertLess(sum(len(s)-1 for s in strokes),8)
        self.assertFalse(any(s[0]==s[-1] for s in strokes))
        value=text_geometry('ТЕСТ 1234',(37.5,55.5),20,False,'APRON')
        shapes=main.map_geometry(value,'text.geo')
        self.assertTrue(all(not s.polygon and len(s.vertices)==2 for s in shapes))
        self.assertEqual(check_syntax(Path('text.geo'),value),[])

    def test_geo_hex_colour_is_syntax_error(self):
        for colour in ('#123456','#abc','$FF123456','0x123456'):
            value=f'55;37;55.1;37.1;{colour};\n'
            issues=check_syntax(Path('test.geo'),value)
            self.assertTrue(any(i.severity=='error' and i.message.startswith('HEX colours are not allowed') for i in issues))
        self.assertEqual(check_syntax(Path('test.geo'),'55;37;55.1;37.1;CUSTOM;\n',colors={'CUSTOM':'#123456'}),[])

    def test_glyph_polygon_preserves_holes_and_detached_marks(self):
        from map_edit import glyph_contours,joined_glyph,text_geometry
        from PIL import Image,ImageDraw
        mask=Image.new('L',(40,40));draw=ImageDraw.Draw(mask)
        draw.rectangle((3,3,35,35),fill=255);draw.rectangle((12,12,25,25),fill=0)
        joined=joined_glyph(glyph_contours(mask))
        rendered=Image.new('L',mask.size);ImageDraw.Draw(rendered).polygon(joined,fill=255)
        self.assertEqual(rendered.getpixel((18,18)),0)
        self.assertEqual(rendered.getpixel((5,5)),255)
        value=text_geometry('ОB iй',(37.5,55.5),20,True,'APRON')
        self.assertEqual(len(main.map_geometry(value,'text.tfl')),4)
        self.assertEqual(check_syntax(Path('text.tfl'),value),[])

    def test_russian_and_english_text_geometry(self):
        from map_edit import text_geometry
        for polygon,suffix in [(True,'.tfl'),(False,'.geo')]:
            value=text_geometry('ТЕСТ Test',(37.5,55.5),20,polygon,'APRON')
            shapes=main.map_geometry(value,'text'+suffix)
            self.assertEqual(len(shapes),8) if polygon else self.assertGreater(len(shapes),10)
            self.assertEqual(check_syntax(Path('text'+suffix),value),[])
            self.assertTrue(all(s.polygon==polygon for s in shapes))
            latitudes=[v.y for s in shapes for v in s.vertices]
            import math
            self.assertAlmostEqual((max(latitudes)-min(latitudes))*6371008.8*math.pi/180,20,delta=.05)

    def test_arc_bearings_units_and_open_geo(self):
        from map_edit import arc_points,bearing_distance,SIZE_UNITS,serialize
        anchor=(49.25,55.6)
        self.assertEqual(SIZE_UNITS['NM'],1852)
        self.assertAlmostEqual(1000*SIZE_UNITS['ft'],304.8)
        points=arc_points(anchor,1852,350,10)
        self.assertEqual(len(points),5)
        for point in points:
            _,distance=bearing_distance(anchor,point)
            self.assertAlmostEqual(distance,1852,places=6)
        self.assertAlmostEqual(bearing_distance(anchor,points[0])[0],350,places=7)
        self.assertAlmostEqual(bearing_distance(anchor,points[-1])[0],10,places=7)
        edges=main.map_geometry(serialize(points,False,'APRON'),'arc.geo')
        self.assertEqual(len(edges),4)
        self.assertNotEqual(edges[-1].vertices[-1].literal,edges[0].vertices[0].literal)
        self.assertEqual(check_syntax(Path('arc.geo'),serialize(points,False,'APRON')),[])

    def test_metric_figures(self):
        import math
        from map_edit import shape_points,serialize
        anchor=(49.25,55.6)
        circle=shape_points('circle',anchor,radius=250)
        unit=6371008.8*math.pi/180
        for lon,lat in circle:
            self.assertAlmostEqual(math.hypot((lon-anchor[0])*unit*math.cos(math.radians(anchor[1])),
                                             (lat-anchor[1])*unit),250,places=6)
        self.assertEqual(len(main.map_geometry(serialize(circle,True),'circle.tfl')[0].vertices),72)
        square=shape_points('square',anchor,(49.26,55.605))
        width=(square[1][0]-anchor[0])*unit*math.cos(math.radians(anchor[1]))
        height=(square[2][1]-anchor[1])*unit
        self.assertAlmostEqual(width,height,places=6)
        self.assertEqual(shape_points('rectangle',anchor,(49.26,55.605))[2],(49.26,55.605))
        with self.assertRaises(ValueError):shape_points('circle',anchor,radius=0)
        with self.assertRaises(ValueError):shape_points('rectangle',anchor,anchor)

    def test_tfl_to_geo_without_header(self):
        from converter import tfl_to_geo
        vertices=('N055.37.21.775;E049.14.40.440;\n'
                  'N055.37.16.040;E049.14.33.461;\n'
                  'N055.37.15.315;E049.14.33.141;\n')
        result=tfl_to_geo(vertices)
        self.assertEqual(result,tfl_to_geo('STATIC;<APRON>;1;<APRON>;\n'+vertices))
        edges=main.map_geometry(result,'converted.geo')
        self.assertEqual(len(edges),3)
        self.assertEqual(edges[-1].vertices[-1].literal,edges[0].vertices[0].literal)
        self.assertEqual(check_syntax(Path('converted.geo'),result),[])
        with self.assertRaises(ValueError):tfl_to_geo('\n'.join(vertices.splitlines()[:2]))

    def test_coordinate_input_detection_geojson_wkt_and_cyrillic(self):
        from converter import parse_coordinate_input,convert_coordinates
        points,kind=parse_coordinate_input('553642.90N 0491641.54Е')
        self.assertIn('Compact',kind)
        self.assertAlmostEqual(points[0][0],49+16/60+41.54/3600)
        self.assertEqual(parse_coordinate_input('LINESTRING (37.5 55.5, 37.6 55.6)')[0],[(37.5,55.5),(37.6,55.6)])
        text='{"type":"FeatureCollection","features":[{"type":"Feature","geometry":{"type":"Point","coordinates":[37.5,55.5]}}]}'
        self.assertEqual(parse_coordinate_input(text)[0],[(37.5,55.5)])
        self.assertEqual(convert_coordinates(text),'N055.30.00.000;E037.30.00.000;\n')
        with self.assertRaises(ValueError):parse_coordinate_input('{"type":"Point","coordinates":[999,999]}')
        self.assertEqual(parse_coordinate_input('lat,lon\n55.5,37.5')[0],[(37.5,55.5)])

    def test_geo_to_tfl_connected_unordered_and_disconnected_chains(self):
        from converter import geo_to_tfl,tfl_to_geo
        triangle=('55;37;55.1;37;BUILDING;\n'
                  '55;37.1;55.1;37;BUILDING;\n'
                  '55;37.1;55;37;BUILDING;\n')
        result=geo_to_tfl(triangle)
        shapes=main.map_geometry(result,'converted.tfl',colors={'BUILDING':'#00c7ff'})
        self.assertEqual(len(shapes),1)
        self.assertEqual(len(shapes[0].vertices),3)
        self.assertEqual(check_syntax(Path('converted.tfl'),result),[])
        reverse=tfl_to_geo(result)
        edges=main.map_geometry(reverse,'converted.geo',colors={'BUILDING':'#00c7ff'})
        self.assertEqual(len(edges),3)
        self.assertEqual(edges[-1].vertices[-1].literal,edges[0].vertices[0].literal)
        self.assertEqual(check_syntax(Path('converted.geo'),reverse),[])
        self.assertEqual(len(main.map_geometry(geo_to_tfl(reverse),'roundtrip.tfl')[0].vertices),3)
        second=triangle.replace('55','56').replace('BUILDING','APRON')
        self.assertEqual(len(main.map_geometry(geo_to_tfl(triangle+'// next\n'+second),'area.tfl')),2)
        with self.assertRaises(ValueError):geo_to_tfl('55;37;55.1;37;BUILDING;')
        with self.assertRaises(ValueError):geo_to_tfl(triangle+'55;37;54;36;BUILDING;')

    def test_coordinate_converter_batch_formats_and_validation(self):
        from converter import convert_coordinates,pz90_to_wgs84,from_cartesian,to_cartesian
        expected='N055.30.00.000;E037.30.00.000;\n'
        self.assertEqual(convert_coordinates('55.5;37.5\n55,5;37,5'),expected*2)
        self.assertEqual(convert_coordinates('55°30\'00"N;37°30\'00"E'),expected)
        self.assertEqual(convert_coordinates('E037.30.00.000;N055.30.00.000'),expected)
        self.assertEqual(convert_coordinates('-55.5;-37.5'),'S055.30.00.000;W037.30.00.000;\n')
        for value in ('garbage','91;37','55.5;37.5\ninvalid'):
            with self.assertRaises(ValueError):convert_coordinates(value)
        lon,lat=pz90_to_wgs84(0,0)
        self.assertLess(lon,0)
        self.assertLess(lat,0)
        self.assertLess(abs(lon),.00001)
        self.assertLess(abs(lat),.00001)
        for point in ((37.5,55.5),(-120,-45),(0,90)):
            result=from_cartesian(*to_cartesian(*point,100,6378137,298.257223563),6378137,298.257223563)
            for actual,wanted in zip(result,point):self.assertAlmostEqual(actual,wanted,places=8)

    def test_snap_to_segment_in_drawing_and_vertex_editing(self):
        from map_edit import EditMap
        edit=EditMap.__new__(EditMap)
        a=SimpleNamespace(x=0,y=0)
        b=SimpleNamespace(x=100,y=0)
        shape=SimpleNamespace(vertices=[a,b],polygon=False)
        edit.shapes=lambda:[(Path('road.geo'),shape)]
        edit.screen=lambda point:point
        edit.location=lambda x,y:(x,y)
        edit.points=[]
        edit.selected=None
        self.assertEqual(edit.snap_vertex(50,8),(50,0))
        self.assertIsNone(edit.snap_target)
        self.assertEqual(edit.snap_vertex(50,11),(50,11))
        edit.selected=(Path('other.geo'),SimpleNamespace(x=50,y=50))
        self.assertEqual(edit.snap_vertex(50,8),(50,0))
        edit.selected=(Path('road.geo'),a)
        self.assertEqual(edit.snap_vertex(50,8),(50,8))
        edit.selected=None
        self.assertEqual(edit.snap_vertex(5,0),(0,0))
        self.assertIs(edit.snap_target,a)
        shape.vertices.append(SimpleNamespace(x=100,y=100))
        shape.polygon=True
        self.assertEqual(edit.snap_vertex(45,55),(50,50))

    def test_missing_satellite_tile_uses_nearest_cached_parent(self):
        from map_edit import EditMap
        from PIL import Image
        edit=EditMap.__new__(EditMap)
        parent=('Google',18,12,20)
        edit.cache={parent:Image.new('RGB',(256,256),'red')}
        target=('Google',20,49,82)
        self.assertEqual(edit.tile_source(target),(parent,(64.0,128.0,128.0,192.0)))
        nearer=('Google',19,24,41)
        edit.cache[nearer]=Image.new('RGB',(256,256),'blue')
        self.assertEqual(edit.tile_source(target),(nearer,(128.0,0.0,256.0,128.0)))
        edit.cache[target]=Image.new('RGB',(256,256),'green')
        self.assertEqual(edit.tile_source(target),(target,None))
        self.assertEqual(edit.tile_source(('Yandex',20,49,82)),(None,None))

    def test_unknown_color_names_and_live_definitions(self):
        line='55;37;55.1;37.1;NOT_DEFINED;'
        issues=check_syntax(Path('edge.geo'),line)
        problem=next(p for p in issues if 'Unknown colour' in p.message)
        self.assertEqual(line[problem.start:problem.end],'NOT_DEFINED')
        self.assertEqual(check_syntax(Path('edge.geo'),line,colors={'NOT_DEFINED':'#123456'}),[])
        for token in ('APRON','TAXI_CENTER','PROHIBIT','#123456','$FF00C7FF','0x123456'):
            self.assertEqual(check_syntax(Path('edge.geo'),line.replace('NOT_DEFINED',token)),[])
        for token in ('WHITE','clWhite','$xyz123','0xGG0000'):
            self.assertTrue(check_syntax(Path('edge.geo'),line.replace('NOT_DEFINED',token)))
        text='[GEO]\n'+line+'\n[DEFINE]\nNOT_DEFINED;#123456;'
        self.assertEqual(check_syntax(Path('sector.isc'),text),[])
        polygon='STATIC;<TYPO>;1;<BUILDING>;\n55;37;\n55.1;37;\n55;37.1;'
        self.assertTrue(any('Unknown colour' in p.message for p in check_syntax(Path('area.tfl'),polygon)))

    def test_opaque_aurora_and_legacy_delphi_scheme_colors(self):
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'reference.clr'
            path.write_text('BUILDING=$FF00C7FF\nTAXIWAYCENTER=$FFFFD200\n'
                            'STOPBAR=$FFFF0000\nGATES=$0032CD9A\n'
                            'RADARBACK=$000C0C0C\nAPRON=$FF2A2A2A',encoding='utf-8')
            colors=main.read_colour_scheme(path)
        self.assertEqual(colors['BUILDING'],'#00c7ff')
        self.assertEqual(colors['TAXIWAYCENTER'],'#ffd200')
        self.assertEqual(colors['STOPBAR'],'#ff0000')
        self.assertEqual(colors['GATES'],'#9acd32')
        self.assertEqual(colors['RADARBACK'],'#0c0c0c')
        self.assertEqual(main.text_color('$112233'),'#332211')
        polygon=main.map_geometry('STATIC;<BUILDING>;1;<BUILDING>;\n55;37;\n55.1;37;\n55;37.1;',
                                  'building.tfl',colors=colors)[0]
        self.assertEqual(polygon.fill,'#00c7ff')

    def test_polygon_named_color_serialization_and_validation(self):
        from map_edit import serialize
        points = [(37.5,55.5),(37.6,55.5),(37.6,55.6)]
        for token in ('BUILDING', '<BUILDING>', 'APRON'):
            text = serialize(points, True, token)
            self.assertIn('STATIC;<'+token.strip('<>')+'>;', text)
            self.assertEqual(check_syntax(Path('area.tfl'), text), [])
        for token in ('BUILDING', '<BUILDING', 'BUILDING>', '<>'):
            text = serialize(points, True, '#123456').replace('#123456', token)
            self.assertTrue(any('angle brackets' in p.message for p in check_syntax(Path('area.tfl'), text)))
        text = serialize(points, True, '#123456')
        self.assertIn('STATIC;#123456;', text)
        shape = main.map_geometry(serialize(points, True, 'BUILDING'), 'area.tfl', colors={'BUILDING':'#123456'})[0]
        self.assertEqual(shape.fill, '#123456')
        self.assertEqual(shape.fill_token, '<BUILDING>')
        editor = main.Editor.__new__(main.Editor)
        path = Path('area.tfl')
        editor.hidden_polygon_colors = {path: {'<BUILDING>'}}
        self.assertFalse(editor.polygon_visible(path, shape))
        self.assertTrue(editor.polygon_visible(Path('other.tfl'), shape))

    def test_track_names_starting_with_hemisphere_letters(self):
        for name in ('SMAA2', 'NORTH', 'EAST', 'WEST'):
            for extension in ('.fir', '.airspace', '.artcc'):
                with self.subTest(name=name, extension=extension):
                    text = f'T;{name};N057.13.51.738;E065.27.32.856;'
                    self.assertEqual(check_syntax(Path('area'+extension), text), [])
        for text in ('T;N057.13.51.738;E065.27.32.856;', 'T;57.2;65.4;'):
            self.assertEqual(check_syntax(Path('area.fir'), text), [])
        issues = check_syntax(Path('area.fir'), 'T;SMAA2;N057.60.51.738;E065.27.32.856;')
        self.assertTrue(any('Minutes' in issue.message for issue in issues))

    def test_duplicate_sections_warn_with_original_line(self):
        text='[INFO]\n55\n// [INFO]\n[info]\n37\n[DEFINE]\n[DEFINE]'
        issues=check_syntax(Path('sector.isc'),text)
        duplicates=[p for p in issues if p.message.startswith('Duplicate section')]
        self.assertEqual([p.line for p in duplicates],[4,7])
        self.assertIn('first declared on line 1',duplicates[0].message)
        self.assertEqual((duplicates[0].start,duplicates[0].end),(0,6))

    def test_editing_hints_cover_standard_extensions_and_sections(self):
        from format_hints import editing_hint
        for extension in main.FILE_MODES:
            with self.subTest(extension=extension):
                self.assertIsNotNone(editing_hint(Path('example'+extension),'',1,0))
        for section in ('INFO','DEFINE','AIRPORT','FIXES','NDB','VOR','GATES','TAXIWAY','RUNWAY',
                        'GEO','FILLCOLOR','AIRSPACE','ARTCC HIGH','MVA','SID','STAR','VFRFIX',
                        'VFRROUTE','VFRRTEENR','HOLDENR','ATC','PROFILE','COLORSCHEME','SYMBOLS','ATIS'):
            self.assertIsNotNone(editing_hint(Path('sector.isc'),f'[{section}]\n',2,0),section)
        self.assertEqual(editing_hint(Path('sector.fir'),'L;AREA;',1,7).format,'L;ID;Latitude;Longitude;FontSize;')
        self.assertEqual(editing_hint(Path('sector.isc'),'[GEO]\nF;coast.geo',2,11).format,'F;relative/path.ext')
        self.assertEqual(editing_hint(Path('sector.tfl'),'STATIC;#808080;1;#ffffff;\n',2,0).format,'Latitude;Longitude;')

    def test_airport_required_and_optional_fields(self):
        valid='USTR;378;0;N057.10.06.000;E065.18.58.000;ROSHCHINO(TYUMEN);'
        self.assertEqual(check_syntax(Path('sector.isc'),'[AIRPORT]\n'+valid),[])
        issues=check_syntax(Path('sector.apt'),'BAD;ABC;0;57.1;65.1;;9;7;')
        for message in ('four letters','Elevation','name is required','Hide flag','between 0 and 4'):
            self.assertTrue(any(message in p.message for p in issues))

    def test_rgb_components_with_percent_signs_are_valid(self):
        text='[DEFINE]\nGREY;%150:%150:%150;\nBORDO;%170:%70:%70;\n'
        self.assertEqual(check_syntax(Path('sector.isc'),text),[])
        self.assertEqual(main.text_color('%150:%150:%150'),'#969696')
        self.assertEqual(main.text_color('%170:%70:%70'),'#aa4646')

    def test_syntax_errors_coordinates_fields_colours_and_polygon(self):
        issues=check_syntax(Path('test.fix'),'BAD;N055.60.00.000;E037.30.00.000;0;0;\nMISSING;55.5;',references={})
        self.assertTrue(any('Minutes' in p.message for p in issues))
        self.assertTrue(any('longitude' in p.message for p in issues))
        issues=check_syntax(Path('area.tfl'),'STATIC;#GG0000;-1;#ffffff;\n55.5;37.5;')
        self.assertTrue(any('colour' in p.message for p in issues))
        self.assertTrue(any('Stroke width' in p.message for p in issues))
        self.assertTrue(any('three vertices' in p.message for p in issues))
        self.assertEqual(check_syntax(Path('test.fix'),'GOOD;55.5;37.5;0;0;'),[])

    def test_official_coordinates_colours_and_fixed_modes(self):
        v,=main.vertices('N0381004627;E0243334904;',1)
        self.assertAlmostEqual(v.y,38+10/60+4.627/3600)
        self.assertAlmostEqual(v.x,24+33/60+34.904/3600)
        self.assertEqual(main.text_color('%48:98:0'),'#306200')
        self.assertEqual(main.text_color('#08466717'),'#466717')
        shapes=main.display_geometry('LGAV_APP LGAV_DEP;#112233;1;#445566;0;\n38.1;24.1;\n38.2;24.2;\n38.3;24.1;', 'area.fcl', 'points')
        self.assertEqual(len(shapes),1)
        self.assertTrue(shapes[0].polygon)
        self.assertEqual((shapes[0].fill,shapes[0].outline),('#112233','#445566'))
        self.assertTrue(shapes[0].filled)
        self.assertEqual(main.display_geometry('A;55.5;37.5;', 'position.atc', 'lines'),[])

    def test_named_reference_routes_and_point_field_positions(self):
        refs={'AMB':(24.1,38.1),'SEKSU':(24.2,38.2),'DONTI':(24.3,38.3)}
        text='SCEL;17L:17R;DONT3B;AMB;AMB;\nAMB;AMB;\nSEKSU;SEKSU;\nDONTI;DONTI;\nAMB;AMB;<br>;\nDONTI;DONTI;'
        shapes=main.display_geometry(text,'SCEL.sid','points',refs)
        self.assertEqual([len(s.vertices) for s in shapes],[3,2])
        self.assertEqual(shapes[0].vertices[0].literal,'AMB;AMB')
        point,=main.display_geometry('ALP;351.000;38.1;24.1;', 'area.ndb', 'polygon')
        self.assertEqual((point.vertices[0].x,point.vertices[0].y),(24.1,38.1))

    def test_official_geo_comment_breaks_and_isc_sections(self):
        shapes=main.display_geometry('38.1;24.1;\n38.2;24.2;\n// new path\n38.3;24.3;\n38.4;24.4;', 'area.geo','auto')
        self.assertEqual([len(s.vertices) for s in shapes],[2,2])
        text='[ATC]\nPOSITION;132.500;\n[FIXES]\nAMB;38.1;24.1;0;0;\n[GEO]\n38.1;24.1;38.2;24.2;'
        shapes=main.display_geometry(text,'area.isc','auto')
        self.assertEqual([len(s.vertices) for s in shapes],[1,2])
        self.assertEqual([s.vertices[0].line for s in shapes],[4,6])

    def test_fir_boundaries_never_join_names_or_label_points(self):
        text = ('T;USSV_ACC;55.5;68.5;\nT;USSV_ACC;55.6;68.6;\n'
                'L;ULLL_CTR/Peterburg control;62.5;46.1;\n'
                'T;ULLL_M3_CTR;62.5;46.1;\nT;ULLL_M3_CTR;62.6;43.3;\n'
                'T;NEXT_CTR;63.5;45.5;\nT;NEXT_CTR;63.6;45.6;')
        shapes = main.display_geometry(text,'anotherfirs.fir','auto')
        self.assertEqual([len(s.vertices) for s in shapes if not s.label],[2,2,2])
        self.assertEqual([[v.line for v in s.vertices] for s in shapes if not s.label],[[1,2],[4,5],[6,7]])
        self.assertEqual([s.label for s in shapes if s.label],['ULLL_CTR/Peterburg control'])
        self.assertEqual(main.default_mode('anotherfirs.fir'),'lines')

    def test_geo_auto_static_blocks_are_open_lines(self):
        shapes = main.display_geometry(POLYGON, 'USTJ.geo', 'auto')
        self.assertEqual([len(s.vertices) for s in shapes], [3,3])
        self.assertTrue(all(not s.polygon for s in shapes))
        row = 'N058.03.40.189;E068.19.49.384;N058.03.39.811;E068.19.48.573;TAXI_CENTER;'
        shapes = main.display_geometry('STATIC;#ffffff;1;#ffffff;\n'+row+'\n'+row, 'USTJ.geo', 'lines')
        self.assertEqual([len(s.vertices) for s in shapes], [2,2])
        shapes = main.display_geometry(row+'\n//4\n'+row, 'USTJ.geo', 'auto')
        self.assertEqual([len(s.vertices) for s in shapes], [2,2])
        self.assertTrue(all(not s.polygon for s in shapes))

    def test_coordinate_notations_and_source_spans(self):
        cases = [
            ('15THR;65.44830;72.73264;1;', 65.44830, 72.73264),
            ('ABARE;71.12056;73.11000;1;', 71.12056, 73.11000),
            ('POINT;55.5;37.5;1;0;', 55.5, 37.5),
            ('POINT;55,5;37,5;1;', 55.5, 37.5),
            ('55.5,37.5', 55.5, 37.5),
            ('55.5 37.5', 55.5, 37.5),
            ('55,5 37,5', 55.5, 37.5),
            ('N55.5 E37.5', 55.5, 37.5),
            ('55.5N,37.5E', 55.5, 37.5),
            ('E37.5 N55.5', 55.5, 37.5),
            ('S55.5 W37.5', -55.5, -37.5),
            ('−55.5;−37.5;', -55.5, -37.5),
            ('N055.30.00.000;E037.30.00.000;', 55.5, 37.5),
            ('55°30\'00"N 37°30\'00"E', 55.5, 37.5),
            ('55°30′00″N;37°30′00″E;', 55.5, 37.5),
            ('55°30.0′N;37°30.0′E;', 55.5, 37.5),
            ('N55 30 00;E37 30 00;', 55.5, 37.5),
            ('N55 30.0;E37 30.0;', 55.5, 37.5),
            ('55:30:00;37:30:00;', 55.5, 37.5),
            ('55 30 00;37 30 00;', 55.5, 37.5),
            ('55.5°;37.5°;', 55.5, 37.5),
            ('553000N;0373000E;', 55.5, 37.5),
            ('5530.0N;03730.0E;', 55.5, 37.5),
            ('lon: 37.5, lat: 55.5', 55.5, 37.5),
        ]
        for text, lat, lon in cases:
            with self.subTest(text=text):
                points = main.vertices(text, 7)
                self.assertEqual(len(points), 1)
                v = points[0]
                self.assertAlmostEqual(v.x, lon)
                self.assertAlmostEqual(v.y, lat)
                self.assertEqual(v.literal, text[v.start:v.end])
                self.assertEqual(v.line, 7)

    def test_invalid_coordinates_and_multiple_decimal_pairs(self):
        for text in ('N055.60.00.000;E037.30.00.000;', '95.5;37.5;',
                     'N55.5 N37.5', 'N-55.5;E37.5;', '// FIX;55.5;37.5;'):
            with self.subTest(text=text):
                self.assertEqual(main.vertices(text,1), [])
        points = main.vertices('ROAD;55.5;37.5;55.6;37.6;',1)
        self.assertEqual(len(points),2)

    def test_explicit_modes_for_arbitrary_extension(self):
        text = '55.1;37.1;\n55.2;37.2;\n55.3;37.1;\n\n56.1;38.1;\n56.2;38.2;\n56.3;38.1;'
        points = main.display_geometry(text, 'airport.txt', 'points')
        self.assertEqual(len(points), 6)
        for mode in ('lines', 'polygon'):
            shapes = main.display_geometry(text, 'airport.txt', mode)
            self.assertEqual([len(s.vertices) for s in shapes], [3, 3])
            self.assertEqual([s.polygon for s in shapes], [mode == 'polygon'] * 2)

    def test_geo_segments_stay_separate_in_line_mode(self):
        row = 'N055.30.00.000;E037.30.00.000;N055.31.00.000;E037.31.00.000;'
        shapes = main.display_geometry(row+'\n'+row, 'airport.txt', 'lines')
        self.assertEqual([len(s.vertices) for s in shapes], [2, 2])

    def test_polygon_blocks_and_source_positions(self):
        shapes = main.map_geometry(POLYGON, 'airport.plf')
        self.assertEqual([len(s.vertices) for s in shapes], [3, 3])
        self.assertTrue(all(s.polygon for s in shapes))
        self.assertEqual(shapes[0].fill, '#134e31')
        self.assertEqual(shapes[0].outline, '#646464')
        self.assertEqual([v.line for v in shapes[0].vertices], [2, 4, 5])
        self.assertEqual(shapes[1].vertices[0].literal, '55.6;37.6')

    def test_line_endpoints_and_comments(self):
        line = 'NAME;N055.30.00.000;E037.30.00.000;N055.31.00.000;E037.31.00.000; // N055.32.00.000;E037.32.00.000;'
        shape, = main.map_geometry(line, 'airport.geo')
        self.assertFalse(shape.polygon)
        self.assertEqual(len(shape.vertices), 2)
        for v in shape.vertices:
            self.assertEqual(line[v.start:v.end], v.literal)
        self.assertEqual(main.map_geometry(';'+line), [])

class MapTests(unittest.TestCase):
    def test_insert_tool_inside_polygon_and_inline_vertices(self):
        from map_edit import EditMap
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch'):
            path=self.b.with_suffix('.tfl')
            for inline in (False,True):
                pairs=['55.5;37.5;','55.5;37.51;','55.51;37.51;','55.51;37.5;']
                value='STATIC;<APRON>;1;<APRON>;\n'+(''.join(pairs) if inline else '\n'.join(pairs))
                path.write_text(value,encoding='utf-8');self.editor.load(path,guarded=True)
                self.editor.map_mode.set('edit');self.editor.change_map_mode()
                edit=self.editor.map_edit;edit.zoom=17
                edit.tool_buttons['insert'].invoke()
                x,y=edit.screen((37.505,55.502))
                event=SimpleNamespace(x=x,y=y,num=1)
                edit.press(event);edit.release(event)
                self.assertEqual(len(main.map_geometry(self.editor.content(),path)[0].vertices),5)
                self.assertEqual(check_syntax(path,self.editor.content()),[])
                self.editor.text.edit_undo()
                self.assertEqual(self.editor.content(),value)

    def test_dialog_dark_header_and_hidden_vertices_default(self):
        self.assertFalse(self.editor.show_vertices.get())
        window=self.editor.create_dialog()
        window.title(self.editor.tr('Map settings'))
        self.assertEqual(window.dark_header.cget('background'),'#151515')
        self.editor.theme_dialog(window)
        self.assertEqual(sum(w is window.dark_header for w in window.winfo_children()),1)
        labels=[w for w in window.dark_header.winfo_children() if isinstance(w,tk.Label)]
        self.assertEqual(len(labels),1)
        self.assertEqual(labels[0].getvar(labels[0].cget('textvariable')),self.editor.tr('Map settings'))
        buttons=[w for w in window.dark_header.winfo_children() if isinstance(w,tk.Button)]
        buttons[0].invoke()
        self.assertFalse(window.winfo_exists())

    def test_save_and_close_buttons_follow_language(self):
        self.editor.autosave_enabled.set(False);self.editor.toggle_autosave()
        self.editor.show_map_settings()
        panel=next(w for w in self.editor.map_settings_window.winfo_children() if isinstance(w,main.ttk.Frame))
        close=next(w for w in panel.winfo_children() if isinstance(w,main.ttk.Button) and w.cget('text')==self.editor.tr('Close'))
        for language,save_label,close_label in [('Русский','Сохранить','Закрыть'),('English','Save','Close')]:
            self.editor.language_choice.set(language);self.editor.change_language()
            self.assertEqual(self.editor.header_save_button.cget('text'),save_label)
            self.assertEqual(close.cget('text'),close_label)

    def test_disable_autosave_and_manual_header_save(self):
        self.editor.load(self.b)
        before=self.b.read_bytes()
        self.editor.autosave_enabled.set(False);self.editor.toggle_autosave()
        self.assertEqual(self.editor.header_save_button.winfo_manager(),'pack')
        self.editor.text.insert('end-1c','\n// manual change\n')
        self.editor.autosave()
        self.assertEqual(self.b.read_bytes(),before)
        with patch('main.messagebox.askyesnocancel',return_value=False) as prompt:
            self.assertTrue(self.editor.guard());prompt.assert_called_once()
        self.editor.header_save_button.invoke()
        self.assertIn(b'// manual change',self.b.read_bytes())
        self.editor.autosave_enabled.set(True);self.editor.toggle_autosave()
        self.assertEqual(self.editor.header_save_button.winfo_manager(),'')

    def test_object_only_selection_magnetic_variation_and_numeric_rotation(self):
        from map_edit import EditMap,serialize
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit');self.editor.change_map_mode()
            edit=self.editor.map_edit
            self.assertFalse(edit.select_object(self.b,1))
            sector=self.b.with_suffix('.isc')
            self.editor.sector_path=sector
            self.editor.project_texts[sector]='[INFO]\n55\n37\n60\n34\n12.5\nInclude\n'
            self.assertEqual(edit.magnetic_variation(),12.5)
            self.editor.project_texts[sector]=self.editor.project_texts[sector].replace('12.5','-8')
            self.assertEqual(edit.magnetic_variation(),-8)
            edit.show_text_dialog();edit.text_input.insert('1.0','ТЕСТ')
            edit.inline_text_format.set('TFL')
            with patch.object(edit,'save_drawn') as save,patch('map_edit.rotate_geometry',wraps=__import__('map_edit').rotate_geometry) as rotate:
                edit.finish_inline_text()
                self.assertEqual(rotate.call_args.args[2],-8)
                save.assert_called_once()
            edit.close_inline_text()
            path=self.b.with_suffix('.tfl');path.write_text('',encoding='utf-8');self.editor.load(path)
            edit.save_drawn(serialize([(37.5,55.5),(37.501,55.5),(37.501,55.501),(37.5,55.501)],True,'APRON'),'.tfl')
            before=self.editor.content()
            self.assertIn(path,edit.marked_object_ranges())
            with patch('map_edit.simpledialog.askfloat',return_value=90):edit.rotate_selected_object()
            self.assertNotEqual(self.editor.content(),before)
            self.assertEqual(check_syntax(path,self.editor.content()),[])
            self.editor.text.edit_undo()
            self.assertEqual(self.editor.content(),before)

    def test_toggle_comments_selection_and_undo(self):
        before='  first;\n\n\tsecond;\nthird;\n'
        self.editor.replace_content(before)
        text=self.editor.text;text.tag_add('sel','1.2','4.0')
        self.editor.toggle_line_comments()
        self.assertEqual(self.editor.content(),'  //first;\n\n\t//second;\nthird;\n')
        self.editor.toggle_line_comments()
        self.assertEqual(self.editor.content(),before)
        text.edit_undo()
        self.assertIn('//first;',self.editor.content())
        text.edit_undo()
        self.assertEqual(self.editor.content(),before)
        text.tag_remove('sel','1.0','end');text.mark_set('insert','4.2')
        event=SimpleNamespace(widget=text,keysym='slash',keycode=191)
        self.assertEqual(self.editor.edit_shortcut(event),'break')
        self.assertEqual(self.editor.content(),'  first;\n\n\tsecond;\n//third;\n')

    def test_header_panel_icons_toggle_independently(self):
        original=self.editor.content()
        panes=self.editor.workspace_panes
        for name,pane in [('files',self.editor.file_structure_pane),('text',self.editor.editor_pane),('map',self.editor.map_pane)]:
            self.editor.panel_buttons[name].invoke()
            self.assertNotIn(str(pane),panes.panes())
        self.assertEqual(panes.panes(),())
        for name in ('map','text','files'):
            self.editor.panel_buttons[name].invoke()
            self.root.update_idletasks()
        self.assertEqual(panes.panes(),tuple(str(p) for p in (self.editor.file_structure_pane,self.editor.editor_pane,self.editor.map_pane)))
        self.assertEqual(self.editor.content(),original)
        self.assertTrue(all(b.instate(['selected']) for b in self.editor.panel_buttons.values()))

    def test_hide_and_restore_file_structure(self):
        structure=str(self.editor.file_structure_pane)
        original=self.editor.content()
        self.editor.show_file_structure.set(False);self.editor.toggle_file_structure()
        self.assertNotIn(structure,self.editor.workspace_panes.panes())
        for mode in ('map','both','text','both'):
            self.editor.workspace_layout.set(mode);self.editor.change_workspace_layout()
            self.root.update_idletasks()
        self.assertEqual(self.editor.workspace_panes.panes(),(str(self.editor.editor_pane),str(self.editor.map_pane)))
        self.editor.show_file_structure.set(True);self.editor.toggle_file_structure()
        self.root.update_idletasks()
        self.assertEqual(self.editor.workspace_panes.panes()[0],structure)
        self.assertEqual(self.editor.content(),original)

    def test_live_define_colours_and_manual_hex(self):
        from map_edit import EditMap
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit');self.editor.change_map_mode()
            edit=self.editor.map_edit
            path=self.b.with_suffix('.def');path.write_text('CUSTOM;#123456;\n',encoding='utf-8')
            self.editor.load(path);edit.refresh_drawing_colors()
            self.assertEqual(edit.drawing_colors['<CUSTOM>'],'#123456')
            self.editor.replace_content('CUSTOM;#654321;\nSECOND;#abcdef;\n')
            edit.refresh_drawing_colors()
            self.assertEqual(edit.drawing_colors['<CUSTOM>'],'#654321')
            self.assertIn('<SECOND>',edit.color_choice['values'])
            edit.draw_color.set('a1b2c3');edit.change_drawing_color()
            self.assertEqual(edit.color_swatch.cget('background'),'#a1b2c3')
            self.assertEqual(edit.drawing_color_token(),'#A1B2C3')
            edit.refresh_drawing_colors()
            self.assertEqual(edit.draw_color.get(),'a1b2c3')

    def test_workspace_layout_preserves_editor_and_map(self):
        original=self.editor.content()
        editor=str(self.editor.editor_pane);map_pane=str(self.editor.map_pane)
        for mode,expected in [('text',[editor]),('map',[map_pane]),('both',[editor,map_pane]),
                              ('map',[map_pane]),('text',[editor]),('both',[editor,map_pane])]:
            self.editor.workspace_layout.set(mode)
            self.editor.change_workspace_layout()
            self.root.update_idletasks()
            panes=self.editor.workspace_panes.panes()
            self.assertEqual([p for p in panes if p in (editor,map_pane)],expected)
            self.assertEqual(self.editor.content(),original)
            self.assertIn(self.b,self.editor.layers)

    def test_rectangle_toolbar_dimensions_and_formats(self):
        from map_edit import EditMap,bearing_distance
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit');self.editor.change_map_mode()
            edit=self.editor.map_edit
            for unit,scale,output in [('m',1,'TFL'),('ft',.3048,'GEO'),('NM',1852,'TFL')]:
                path=self.b.with_suffix('.'+output.lower())
                if not path.exists():path.write_text('',encoding='utf-8')
                self.editor.load(path)
                edit.tool_buttons['rectangle'].invoke()
                fields=edit.dimensions_fields
                self.assertEqual(fields['kind'].get(),self.editor.tr('Rectangle'))
                fields['anchor'].set('55.5;37.5');fields['width'].set('2');fields['height'].set('3')
                fields['unit'].set(unit);fields['format'].set(output)
                edit.dimensions_apply.invoke()
                self.assertFalse(edit.dimensions_dialog.winfo_exists())
                shapes=main.map_geometry(self.editor.content(),path)
                vertices=shapes[-1].vertices if output=='TFL' else [s.vertices[0] for s in shapes[-4:]]
                self.assertEqual(len(vertices),4)
                a,b,c=vertices[:3]
                self.assertAlmostEqual(bearing_distance((a.x,a.y),(b.x,b.y))[1],2*scale,delta=max(.05,scale*.005))
                self.assertAlmostEqual(bearing_distance((b.x,b.y),(c.x,c.y))[1],3*scale,delta=max(.05,scale*.005))
                self.assertEqual(check_syntax(path,self.editor.content()),[])

    def test_circle_and_text_toolbar_dialogs(self):
        from map_edit import EditMap,bearing_distance
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit');self.editor.change_map_mode()
            edit=self.editor.map_edit
            self.editor.load(self.b)
            edit.tool_buttons['circle'].invoke()
            self.assertTrue(edit.dimensions_dialog.winfo_exists())
            fields=edit.dimensions_fields
            self.assertEqual(fields['rotation'].get(),'0')
            fields['anchor'].set('55.5;37.5');fields['radius'].set('1');fields['unit'].set('NM')
            fields['format'].set('GEO');fields['rotation'].set('90')
            edit.dimensions_apply.invoke()
            self.assertFalse(edit.dimensions_dialog.winfo_exists())
            edges=main.map_geometry(self.editor.content(),self.b)[-72:]
            self.assertEqual(len(edges),72)
            first=edges[0].vertices[0]
            _,distance=bearing_distance((37.5,55.5),(first.x,first.y))
            self.assertAlmostEqual(distance,1852,delta=1)
            path=self.b.with_suffix('.tfl');path.write_text('',encoding='utf-8');self.editor.load(path)
            edit.tool_buttons['text'].invoke()
            self.assertIsNone(getattr(edit,'inline_text_frame',None))
            event=SimpleNamespace(x=120,y=90)
            edit.press(event);edit.release(event)
            self.assertEqual(edit.inline_text_position,(120,90))
            self.assertTrue(edit.text_dialog.winfo_exists())
            self.assertIs(edit.text_dialog.master,edit.canvas)
            edit.text_input.insert('1.0','AB\nЯ')
            edit.inline_text_format.set('TFL')
            edit.finish_inline_text()
            self.assertFalse(edit.text_dialog.winfo_exists())
            self.assertEqual(len(main.map_geometry(self.editor.content(),path)),3)
            self.assertEqual(check_syntax(path,self.editor.content()),[])
            self.assertEqual(edit.tool.get(),'transform')

    def test_discouraged_formats_have_yellow_warning(self):
        for suffix in ('.plf','.txt'):
            path=self.b.with_suffix(suffix)
            path.write_text(POLYGON if suffix=='.plf' else 'example',encoding='utf-8')
            self.assertTrue(self.editor.load(path))
            self.assertEqual(self.editor.format_warning_label.winfo_manager(),'pack')
            issues=self.editor.check_file_syntax(path,self.editor.content())
            self.assertTrue(any(i.severity=='warning' and 'not recommended' in i.message for i in issues))
            node=next(n for n in self.editor.layer_list.get_children() if self.editor.layer_list.item(n,'text')==path.name)
            self.assertEqual(self.editor.layer_list.item(node,'image'),(str(self.editor.warning_icon),))
        self.editor.load(self.b)
        self.assertEqual(self.editor.format_warning_label.winfo_manager(),'')

    def test_compact_legacy_text_strips(self):
        from map_edit import EditMap,serialize
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit');self.editor.change_map_mode()
            path=self.b.with_suffix('.tfl');path.write_text('',encoding='utf-8');self.editor.load(path)
            edit=self.editor.map_edit
            value='// Text geometry\n'
            for i in range(30):
                y=55.5+i*.00001
                value+=serialize([(37.5,y),(37.501,y),(37.501,y+.00001),(37.5,y+.00001)],True,'APRON')
            edit.save_drawn(value,'.tfl')
            edit.optimize_selected_text()
            shapes=main.map_geometry(self.editor.content(),path)
            self.assertEqual(len(shapes),1)
            self.assertLess(len(shapes[0].vertices),10)
            self.assertEqual(check_syntax(path,self.editor.content()),[])

    def test_whole_text_object_transform_and_reload(self):
        from map_edit import EditMap,text_geometry
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit');self.editor.change_map_mode()
            self.root.update_idletasks()
            edit=self.editor.map_edit
            path=self.b.with_suffix('.tfl');path.write_text('',encoding='utf-8')
            self.editor.load(path)
            edit.save_drawn(text_geometry('AB Я',(37.5,55.5),10,True,'APRON'),'.tfl')
            self.assertEqual(edit.tool.get(),'transform')
            selection=edit.object_selection
            self.assertGreater(len(selection['vertices']),10)
            left,top,right,bottom=edit.object_bounds
            edit.begin_object_drag(SimpleNamespace(x=(left+right)/2,y=(top+bottom)/2))
            with patch.object(edit,'shapes',side_effect=AssertionError('Static geometry must stay cached')), \
                 patch.object(self.editor,'update_polygon_filter',side_effect=AssertionError('No full redraw while dragging')):
                edit.preview_object_drag(SimpleNamespace(x=(left+right)/2+15,y=(top+bottom)/2+10))
                self.assertTrue(edit.canvas.find_withtag('object_preview'))
            edit.object_drag=None;edit.object_drag_ready=False;edit.object_preview={}
            original=[(v.x,v.y) for v in selection['vertices']]
            anchor=((min(x for x,y in original)+max(x for x,y in original))/2,
                    (min(y for x,y in original)+max(y for x,y in original))/2)
            edit.object_drag={'mode':'move','anchor':anchor,'start':anchor}
            event=SimpleNamespace(x=0,y=0)
            with patch.object(edit,'location',return_value=(anchor[0]+.001,anchor[1]+.002)):
                edit.preview_object_drag(event)
            for point,v in zip(original,selection['vertices']):
                result=edit.object_preview[(path,v.line,v.start,v.end)]
                self.assertAlmostEqual(result[0]-point[0],.001)
                self.assertAlmostEqual(result[1]-point[1],.002)
            edit.commit_object_transform()
            moved=self.editor.content()
            self.assertEqual(check_syntax(path,moved),[])
            self.editor.text.edit_undo()
            self.assertNotEqual(self.editor.content(),moved)
            self.editor.text.edit_redo();self.editor.refresh()
            self.assertTrue(edit.select_object(path,3))
            selection=edit.object_selection
            anchor=(sum(v.x for v in selection['vertices'])/len(selection['vertices']),
                    sum(v.y for v in selection['vertices'])/len(selection['vertices']))
            edit.object_drag={'mode':'scale','anchor':anchor,'start':(anchor[0]+.001,anchor[1])}
            with patch.object(edit,'location',return_value=(anchor[0]+.002,anchor[1])):edit.preview_object_drag(event)
            v=selection['vertices'][0]
            result=edit.object_preview[(path,v.line,v.start,v.end)]
            self.assertAlmostEqual(result[0]-anchor[0],2*(v.x-anchor[0]))
            edit.commit_object_transform()
            self.assertEqual(check_syntax(path,self.editor.content()),[])
            selection=edit.object_selection
            anchor=(sum(v.x for v in selection['vertices'])/len(selection['vertices']),
                    sum(v.y for v in selection['vertices'])/len(selection['vertices']))
            import math
            factor=math.cos(math.radians(anchor[1]))
            edit.object_drag={'mode':'rotate','anchor':anchor,'start':(anchor[0]+.001,anchor[1])}
            with patch.object(edit,'location',return_value=(anchor[0],anchor[1]+.001*factor)):
                edit.preview_object_drag(event)
            v=selection['vertices'][0];result=edit.object_preview[(path,v.line,v.start,v.end)]
            self.assertAlmostEqual((result[0]-anchor[0])*factor,-(v.y-anchor[1]))
            self.assertAlmostEqual(result[1]-anchor[1],(v.x-anchor[0])*factor)
            edit.commit_object_transform()
            edit.cancel()
            self.editor.load(self.b);self.editor.load(path)
            self.assertTrue(edit.select_object(path,3))
            self.assertGreater(len(edit.object_selection['vertices']),10)
            self.editor.load(self.b)
            before=self.editor.content()
            edit.save_drawn(text_geometry('Hi',(37.5,55.5),10,False,'APRON'),'.geo')
            self.assertTrue(self.editor.content().startswith(before))
            self.assertGreater(len(edit.object_selection['vertices']),10)
            first=edit.object_selection['first']
            self.assertTrue(all(v.line>=first for v in edit.object_selection['vertices']))
            edit.cancel()
            self.assertEqual(edit.object_preview,{})

    def test_shapes_resize_and_disabled_satellite(self):
        from map_edit import EditMap,shape_points
        self.editor.show_satellite.set(False)
        with patch.object(EditMap,'fetch') as fetch:
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            self.root.update_idletasks()
            edit=self.editor.map_edit
            self.assertEqual(edit.pending,set())

            self.editor.load(self.b)
            edit.tool.set('text')
            edit.figure_format.set('GEO')
            with patch('map_edit.simpledialog.askstring',return_value='Тест Test'),patch('map_edit.simpledialog.askfloat',return_value=10):
                edit.draw_text((37.5,55.5))
            self.assertIn('// Text geometry',self.editor.content())
            self.assertEqual(check_syntax(self.b,self.editor.content()),[])
            edit.figure_format.set('GEO')
            edit.tool.set('circle')
            edit.points=shape_points('circle',(37.5,55.5),radius=100)
            edit.finish()
            edges=main.map_geometry(self.editor.content(),self.b)[-72:]
            self.assertEqual(len(edges),72)
            self.assertEqual(edges[0].vertices[0].literal,edges[-1].vertices[-1].literal)
            edit.tool.set('resize_circle')
            edit.selected=(self.b,edges[0].vertices[0])
            edit.resize_circle(radius=200)
            edges=main.map_geometry(self.editor.content(),self.b)[-72:]
            expected=shape_points('circle',(37.5,55.5),radius=200)[0]
            self.assertAlmostEqual(edges[0].vertices[0].x,expected[0],places=6)
            fetch.assert_not_called()
            path=self.b.with_suffix('.tfl')
            path.write_text('',encoding='utf-8')
            self.editor.load(path)
            edit.figure_format.set('TFL')
            edit.tool.set('circle')
            edit.points=[(37.5,55.5)]
            with patch('map_edit.simpledialog.askfloat',return_value=100):edit.set_radius()
            shape=main.map_geometry(self.editor.content(),path)[0]
            self.assertEqual(len(shape.vertices),72)
            edit.tool.set('resize_circle')
            edit.selected=(path,shape.vertices[0])
            with patch('map_edit.simpledialog.askfloat',return_value=200):edit.set_radius()
            resized=main.map_geometry(self.editor.content(),path)[0]
            expected=shape_points('circle',(37.5,55.5),radius=200)[0]
            self.assertAlmostEqual(resized.vertices[0].x,expected[0],places=6)
            self.assertEqual(check_syntax(path,self.editor.content()),[])
            self.assertEqual(edit.pending,set())

    def test_add_folder_layers_includes_subfolders_and_excludes_other_airports(self):
        folder = Path(self.temp.name)/'airport'
        nested = folder/'ground'
        nested.mkdir(parents=True)
        line = folder/'edge.geo'
        point = nested/'gates.gts'
        line.write_text('55;37;55.1;37.1;', encoding='utf-8')
        point.write_text('A1;TEST;55;37;', encoding='utf-8')
        (folder/'scheme.clr').write_text('COAST=clWhite', encoding='utf-8')
        (folder/'edge.geo.bak').write_text('backup', encoding='utf-8')
        self.editor.layers.clear()
        self.editor.update_layer_list()
        self.editor.add_folder_layers(folder)
        self.assertEqual(set(self.editor.layers), {line.resolve(), point.resolve()})
        self.editor.layers[line.resolve()]['visible'] = False
        self.editor.add_folder_layers(folder)
        self.assertTrue(all(layer['visible'] for layer in self.editor.layers.values()))

    def test_replace_all_and_selection_scope_with_undo(self):
        before='EDGE outside\nedge inside EDGE\nEDGE outside\n'
        self.editor.replace_content(before)
        self.editor.text.tag_add('sel','2.0','2.end')
        with patch.object(main.simpledialog,'askstring',side_effect=['edge','new']):
            self.editor.find_replace(True)
        self.assertEqual(self.editor.content(),'EDGE outside\nnew inside new\nEDGE outside\n')
        self.assertEqual(self.editor.text.get('sel.first','sel.last'),'new inside new')
        self.editor.text.edit_undo()
        self.assertEqual(self.editor.content(),before)
        self.assertEqual(self.editor.replace_text('edge',''),4)
        self.assertEqual(self.editor.content(),' outside\n inside \n outside\n')
        self.editor.replace_content('a.b aXb a.b')
        self.assertEqual(self.editor.replace_text('a.b',r'\1'),2)
        self.assertEqual(self.editor.content(),r'\1 aXb \1')

    def test_selection_replace_requires_selection_and_handles_cancel(self):
        before=self.editor.content()
        with patch.object(main.messagebox,'showinfo') as info, patch.object(main.simpledialog,'askstring') as prompt:
            self.editor.find_replace(True)
            info.assert_called_once()
            prompt.assert_not_called()
        self.editor.text.tag_add('sel','1.0','1.end')
        with patch.object(main.simpledialog,'askstring',side_effect=['55',None]):
            self.editor.find_replace(True)
        self.assertEqual(self.editor.content(),before)

    def test_tree_preserves_expansion_on_create_and_rename(self):
        folder=Path(self.temp.name)/'nested'
        folder.mkdir()
        original=folder/'original.geo'
        original.write_text('55;37;55.1;37.1;',encoding='utf-8')
        self.editor.folder=Path(self.temp.name)
        self.editor.project_directories=[folder]
        self.editor.refresh_project_tree()
        def node(path):
            return next(n for n in self.editor.project_tree_nodes() if self.editor.tree.item(n,'values')[0]==str(path))
        self.editor.tree.item(node(folder),open=True)
        self.editor.tree.selection_set(node(original))
        self.assertTrue(self.editor.rename_file(original,'renamed.geo'))
        self.assertTrue(self.editor.tree.item(node(folder),'open'))
        self.assertEqual(self.editor.tree.selection(),(node(folder/'renamed.geo'),))
        with patch.object(self.editor,'creation_target',return_value=folder/'created.geo'):
            self.editor.create_file()
        self.assertTrue(self.editor.tree.item(node(folder),'open'))
        self.assertTrue((folder/'created.geo').exists())

    def test_converter_map_preview_matches_converted_output(self):
        from converter_map import CoordinatePreview
        self.editor.replace_content('55.5;37.5\n55.6;37.6')
        self.editor.text.tag_add('sel','1.0','end-1c')
        with patch.object(CoordinatePreview,'fetch'):
            self.editor.show_coordinate_converter()
            window=next(w for w in self.root.winfo_children() if isinstance(w,tk.Toplevel) and w.title()=='Coordinate converter')
            def descendants(widget):
                children=list(widget.winfo_children())
                return children+[v for child in children for v in descendants(child)]
            widgets=descendants(window)
            choice=next(w for w in widgets if isinstance(w,main.ttk.Combobox) and 'WGS-84' in w.cget('values'))
            choice.set('WGS-84')
            next(w for w in widgets if isinstance(w,main.ttk.Button) and w.cget('text')=='Convert').invoke()
            preview=next(w for w in widgets if isinstance(w,CoordinatePreview))
            self.assertEqual(preview.points,[(37.5,55.5),(37.6,55.6)])
            self.assertEqual(len([item for item in preview.canvas.find_all() if preview.canvas.type(item)=='oval']),2)
            next(w for w in widgets if isinstance(w,main.ttk.Button) and w.cget('text')=='Insert into editor').invoke()
            self.assertEqual(self.editor.content(),'N055.30.00.000;E037.30.00.000;\nN055.36.00.000;E037.36.00.000;\n')
            self.editor.text.edit_undo()
            self.assertEqual(self.editor.content(),'55.5;37.5\n55.6;37.6')

    def test_delete_file_cancellation_and_cleanup(self):
        with patch.object(main.messagebox,'askyesno',return_value=False):
            self.assertFalse(self.editor.delete_file(self.a))
        self.assertTrue(self.a.exists())
        with patch.object(main.messagebox,'askyesno',return_value=True):
            self.assertTrue(self.editor.delete_file(self.a))
        self.assertFalse(self.a.exists())
        self.assertNotIn(self.a,self.editor.layers)
        self.assertNotIn(self.a,self.editor.project_files)
        self.assertIsNone(self.editor.path)
        self.assertEqual(self.editor.content(),'')
        self.assertTrue(self.b.exists())

    def test_rename_file_preserves_editor_and_layer_and_rejects_collision(self):
        before = self.editor.content()
        target = self.a.with_name('renamed.geo')
        self.assertTrue(self.editor.rename_file(self.a, target.name))
        self.assertFalse(self.a.exists())
        self.assertTrue(target.exists())
        self.assertEqual(self.editor.path, target)
        self.assertEqual(self.editor.content(), before)
        self.assertIn(target, self.editor.layers)
        self.assertNotIn(self.a, self.editor.layers)
        self.assertEqual(self.editor.display_modes[target], 'lines')
        with patch.object(main.messagebox, 'showerror'):
            self.assertFalse(self.editor.rename_file(target, self.b.name))
            self.assertFalse(self.editor.rename_file(target, '../outside.geo'))
        self.assertTrue(target.exists())
        self.assertTrue(self.b.exists())

    def test_delete_selected_satellite_vertex(self):
        from map_edit import EditMap
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            edit=self.editor.map_edit
            edit.tool.set('edit')
            vertex=main.map_geometry(self.editor.content(),self.a)[0].vertices[0]
            x,y=edit.screen((vertex.x,vertex.y))
            event=SimpleNamespace(x=x,y=y,num=1)
            edit.press(event);edit.release(event)
            self.assertIsNotNone(edit.selected)
            original=self.editor.content()
            edit.delete_vertex()
            self.assertEqual(self.editor.content(),original)  # Keep triangles valid.
            self.editor.load(self.b)
            self.editor.text.insert('end-1c',' // Keep comment')
            self.editor.autosave()
            edit.selected=(self.b,main.map_geometry(self.editor.content(),self.b)[0].vertices[0])
            edit.delete_vertex()
            self.assertEqual(main.map_geometry(self.editor.content(),self.b),[])
            self.assertIn('// Keep comment',self.b.read_text(encoding='utf-8'))
            self.editor.text.edit_undo()
            self.assertEqual(len(main.map_geometry(self.editor.content(),self.b)),1)
            self.editor.load(self.a)
            self.editor.text.insert('4.0','N055.32.00.000;E037.32.00.000;\n')
            self.editor.autosave()
            edit.selected=(self.a,main.map_geometry(self.editor.content(),self.a)[0].vertices[0])
            edit.delete_vertex()
            self.assertEqual(len(main.map_geometry(self.editor.content(),self.a)[0].vertices),3)
            self.assertIn('// inside block',self.editor.content())

    def test_satellite_add_named_point_and_insert_vertex(self):
        from map_edit import EditMap
        with patch.object(EditMap,'fetch'):
            self.editor.load(self.b)
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            edit=self.editor.map_edit
            edit.zoom=18
            before=self.editor.content()
            a,b=main.map_geometry(before,self.b)[0].vertices
            ax,ay=edit.screen((a.x,a.y));bx,by=edit.screen((b.x,b.y))
            edit.insert_vertex((ax+bx)/2,(ay+by)/2)
            shapes=main.map_geometry(self.editor.content(),self.b)
            self.assertEqual(len(shapes),2)
            self.assertEqual(shapes[0].vertices[1].literal,shapes[1].vertices[0].literal)
            self.editor.text.edit_undo()
            self.assertEqual(self.editor.content(),before)
            self.editor.load(self.a)
            a,b=main.map_geometry(self.editor.content(),self.a)[0].vertices[:2]
            ax,ay=edit.screen((a.x,a.y));bx,by=edit.screen((b.x,b.y))
            edit.insert_vertex((ax+bx)/2,(ay+by)/2)
            self.assertEqual(len(main.map_geometry(self.editor.content(),self.a)[0].vertices),4)
            target=Path(self.temp.name)/'points.fix'
            edit.tool.set('point')
            edit.points=[(37.5,55.5)]
            with patch('map_edit.filedialog.asksaveasfilename',return_value=str(target)), patch('map_edit.simpledialog.askstring',return_value='NEWFIX'):
                edit.finish()
            self.assertIn('NEWFIX;',target.read_text(encoding='utf-8'))
            self.assertEqual(len(main.display_geometry(self.editor.content(),target,'auto')),1)
            self.assertEqual(check_syntax(target,self.editor.content()),[])
            self.assertEqual(edit.points,[])
            event=SimpleNamespace(x=120,y=100,num=1)
            with patch('map_edit.simpledialog.askstring',return_value='') as prompt:
                edit.press(event)
                edit.release(event)
                prompt.assert_called_once()
            self.assertIn('FIX1;',self.editor.content())
            with patch('map_edit.simpledialog.askstring',return_value=''):
                edit.press(event)
                edit.release(event)
            self.assertIn('FIX2;',self.editor.content())
            self.assertNotIn('\n\n',self.editor.content())
            before=self.editor.content()
            with patch('map_edit.simpledialog.askstring',return_value=None):
                edit.press(event)
                edit.release(event)
            self.assertEqual(self.editor.content(),before)

    def test_satellite_vertex_drag_and_provider_switch(self):
        from map_edit import EditMap,world,geographic
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            edit=self.editor.map_edit
            edit.tool.set('edit')
            vertex=main.map_geometry(self.editor.content(),self.a)[0].vertices[0]
            x,y=edit.screen((vertex.x,vertex.y))
            edit.press(SimpleNamespace(x=x,y=y,num=1))
            self.assertIsNotNone(edit.selected)
            edit.drag(SimpleNamespace(x=x+20,y=y+10))
            expected=edit.edit_position
            edit.release(SimpleNamespace(x=x+20,y=y+10))
            saved=main.map_geometry(self.a.read_text(encoding='utf-8'),self.a)[0].vertices[0]
            self.assertAlmostEqual(saved.x,expected[0],places=6)
            self.assertAlmostEqual(saved.y,expected[1],places=6)
            center=geographic(*edit.center,edit.zoom)
            edit.provider.set('Yandex')
            edit.change_provider()
            actual=geographic(*edit.center,edit.zoom,True)
            self.assertAlmostEqual(actual[0],center[0],places=8)
            self.assertAlmostEqual(actual[1],center[1],places=8)
            for point in [(37.5,55.5),(65.324,57.173),(-120,-45)]:
                actual=geographic(*world(*point,17,True),17,True)
                for a,b in zip(actual,point):self.assertAlmostEqual(a,b,places=8)

    def test_map_settings_and_satellite_contrast(self):
        from map_edit import EditMap
        from PIL import Image
        self.editor.map_settings_button.invoke()
        window=self.editor.map_settings_window
        self.assertTrue(window.winfo_exists())
        self.editor.map_settings_button.invoke()
        self.assertIs(self.editor.map_settings_window,window)
        self.assertFalse(self.editor.show_vertices.get())
        self.editor.vertices_toggle.invoke()
        self.assertTrue(self.editor.show_vertices.get())
        self.editor.satellite_contrast.set(1.5)
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            edit=self.editor.map_edit
            tile=Image.new('RGB',(256,256),'#808080')
            key=next(iter(edit.pending))
            edit.cache[key]=tile
            with patch('map_edit.ImageEnhance.Contrast',wraps=__import__('PIL.ImageEnhance',fromlist=['Contrast']).Contrast) as contrast:
                edit.redraw()
                contrast.assert_called_once_with(tile)
                cached_image=edit.tile_images[key]
                edit.redraw()
                self.assertIs(edit.tile_images[key],cached_image)
                self.editor.contrast_reset_button.invoke()
                self.assertEqual(self.editor.satellite_contrast.get(),1.0)
                self.assertIsNot(edit.tile_images[key],cached_image)
                self.assertIs(edit.cache[key],tile)
        window.destroy()
        self.editor.show_map_settings()
        self.assertTrue(self.editor.map_settings_window.winfo_exists())

    def test_satellite_ctrl_select_and_delete_chain(self):
        from map_edit import EditMap
        with patch.object(EditMap,'fetch'):
            self.editor.load(self.b)
            before=('// first\n55.5;37.5;55.51;37.51;WHITE;\n'
                    '55.51;37.51;55.52;37.52;WHITE; // inline note\n'
                    '// second\n55.53;37.53;55.54;37.54;WHITE;\n'
                    '// third\n55.55;37.55;55.56;37.56;WHITE;\n')
            self.editor.replace_content(before)
            self.editor.autosave()
            self.editor.refresh()
            self.editor.layers[self.a]['visible']=False
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            edit=self.editor.map_edit
            edit.tool.set('edit')
            edit.zoom=18
            for index,expected_range in [(0,(2,4)),(2,(5,6)),(3,(7,8))]:
                vertex=main.map_geometry(before,self.b)[index].vertices[0]
                x,y=edit.screen((vertex.x,vertex.y))
                event=SimpleNamespace(x=x,y=y,num=1,state=4)
                edit.press(event)
                edit.release(event)
                self.assertEqual(edit.selected_chain[1:3],expected_range)
            edit.cancel()
            vertex=main.map_geometry(before,self.b)[0].vertices[0]
            x,y=edit.screen((vertex.x,vertex.y))
            edit.press(SimpleNamespace(x=x,y=y,num=1,state=0))
            self.assertIsNone(edit.selected_chain)
            edit.press(SimpleNamespace(x=x,y=y,num=1,state=4))
            edit.drag(SimpleNamespace(x=x+30,y=y+30))
            self.assertIsNone(edit.edit_position)
            edit.pan_press(SimpleNamespace(x=x,y=y,num=3))
            edit.drag(SimpleNamespace(x=x+20,y=y+20),True)
            self.assertIsNotNone(edit.selected_chain)
            edit.delete_button.invoke()
            expected='// first\n// second'+before.split('// second',1)[1]
            self.assertEqual(self.editor.content(),expected)
            self.assertEqual(self.b.read_text(encoding='utf-8'),expected)
            self.assertIsNone(edit.selected_chain)
            self.editor.text.edit_undo()
            self.assertEqual(self.editor.content(),before)
            edit.cancel()
            self.editor.refresh()
            x,y=edit.screen((vertex.x,vertex.y))
            edit.press(SimpleNamespace(x=x,y=y,num=1,state=0))
            edit.release(SimpleNamespace(x=x,y=y,num=1))
            self.root.deiconify()
            self.root.update()
            edit.canvas.focus_force()
            self.root.update()
            edit.canvas.event_generate('<Delete>')
            self.root.update()
            self.assertEqual(self.editor.content(),'// first\n'+before.split('\n',2)[2])

    def test_satellite_pan_and_exact_vertex_snap(self):
        from map_edit import EditMap
        with patch.object(EditMap,'fetch'):
            self.editor.load(self.b)
            self.editor.replace_content('55.500000123;37.500000123;55.501234567;37.501234567;WHITE;\n'
                                        '55.502;37.502;55.503456789;37.503456789;WHITE;\n')
            self.editor.autosave()
            self.editor.refresh()
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            edit=self.editor.map_edit
            edit.tool.set('edit')
            edit.zoom=18
            shapes=main.map_geometry(self.editor.content(),self.b)
            first,target=shapes[0].vertices
            x,y=edit.screen((first.x,first.y))
            edit.press(SimpleNamespace(x=x,y=y,num=1))
            selected=edit.selected
            center=edit.center
            edit.pan_press(SimpleNamespace(x=100,y=100,num=3))
            edit.drag(SimpleNamespace(x=130,y=120),True)
            self.assertEqual(edit.center,(center[0]-30,center[1]-20))
            self.assertEqual(edit.selected,selected)
            self.assertIsNone(edit.edit_position)
            for key,delta in [('Right',(40,0)),('Down',(0,40)),('Left',(-40,0)),('Up',(0,-40))]:
                before=edit.center
                self.assertEqual(edit.pan_key(SimpleNamespace(keysym=key)),'break')
                self.assertEqual(edit.center,(before[0]+delta[0],before[1]+delta[1]))
            for target in (target,shapes[1].vertices[1]):
                current=main.map_geometry(self.editor.content(),self.b)[0].vertices[0]
                x,y=edit.screen((current.x,current.y))
                edit.press(SimpleNamespace(x=x,y=y,num=1))
                x,y=edit.screen((target.x,target.y))
                edit.drag(SimpleNamespace(x=x+2,y=y+2))
                self.assertEqual(edit.edit_position,(target.x,target.y))
                edit.release(SimpleNamespace(x=x+2,y=y+2))
                saved=main.map_geometry(self.b.read_text(encoding='utf-8'),self.b)[0].vertices[0]
                self.assertEqual((saved.x,saved.y),(target.x,target.y))
                self.assertEqual(saved.literal,target.literal)
                self.assertIsNone(edit.snap_target)

    def test_tfl_color_filter_panel(self):
        path = self.a.with_suffix('.tfl')
        self.editor.path = path
        self.editor.layers.clear()
        self.editor.layers[path]={'text':POLYGON,'visible':True}
        self.editor.replace_content(POLYGON)
        self.editor.render()
        panel = self.editor.polygon_filter_panels[self.editor.canvas]
        self.assertEqual(panel.winfo_manager(), 'place')
        count=lambda:sum(self.editor.canvas.type(item)=='polygon' for item in self.editor.canvas.find_all())
        self.assertEqual(count(),2)
        self.assertTrue(panel.winfo_children()[0].cget('text').startswith('− '))
        rows = [child for child in panel.winfo_children() if isinstance(child, main.ttk.Frame)]
        self.assertEqual(len(rows), 2)
        toggle = next(child for child in rows[0].winfo_children() if isinstance(child, main.ttk.Checkbutton))
        toggle.invoke()
        self.assertIn('#134E31', self.editor.hidden_polygon_colors[path])
        self.assertEqual(count(),1)
        rows = [child for child in panel.winfo_children() if isinstance(child, main.ttk.Frame)]
        next(child for child in rows[0].winfo_children() if isinstance(child,main.ttk.Checkbutton)).invoke()
        self.assertEqual(count(),2)
        panel.winfo_children()[0].invoke()
        self.assertTrue(self.editor.polygon_filter_collapsed)
        self.assertTrue(panel.winfo_children()[0].cget('text').startswith('+ '))
        self.assertEqual(len(panel.winfo_children()), 1)
        self.editor.path = self.a
        self.editor.render()
        self.assertEqual(panel.winfo_manager(), '')

    def test_satellite_projection_and_drawing_saved_to_current_file(self):
        from map_edit import world,geographic,serialize,EditMap
        point=(65.324,57.173)
        lon,lat=geographic(*world(*point,17),17)
        self.assertAlmostEqual(lon,point[0],places=9)
        self.assertAlmostEqual(lat,point[1],places=9)
        points=[point,(65.325,57.174),(65.324,57.175)]
        polygon=main.map_geometry(serialize(points,True),'new.tfl')
        self.assertEqual(len(polygon),1)
        self.assertTrue(polygon[0].polygon)
        self.assertEqual(len(polygon[0].vertices),3)
        line=serialize(points,False)
        self.assertEqual(len(main.map_geometry(line,'new.geo')),2)
        for token,colors,expected in [('clRed',{},'#ff0000'),('APRON',{'APRON':'#123456'},'#123456')]:
            with self.subTest(color=token):
                shapes=main.map_geometry(serialize(points,False,token),'new.geo',colors=colors)
                self.assertTrue(all(shape.outline==expected for shape in shapes))
                shape=main.map_geometry(serialize(points,True,token),'new.tfl',colors=colors)[0]
                self.assertEqual((shape.fill,shape.outline),(expected,expected))
        self.editor.load(self.b)
        original=self.b.read_text(encoding='utf-8')
        with patch.object(EditMap,'fetch'):
            self.editor.map_mode.set('edit')
            self.editor.change_map_mode()
            edit=self.editor.map_edit
            self.assertTrue(edit.active)
            self.editor.defined_colors['CUSTOM']='#123456'
            edit.refresh_drawing_colors()
            self.assertIn('<CUSTOM>',edit.color_choice['values'])
            edit.draw_color.set('<CUSTOM>')
            edit.change_drawing_color()
            self.assertEqual(edit.color_swatch.cget('background'),'#123456')
            edit.tool.set('line')
            edit.points=points
            edit.finish()
            saved=self.b.read_text(encoding='utf-8')
            self.assertTrue(saved.startswith(original))
            self.assertIn('//\n',saved)
            self.assertIn(';CUSTOM;',saved)
            self.assertEqual(edit.points,[])
            self.editor.map_mode.set('view')
            self.editor.change_map_mode()
            self.assertFalse(edit.active)

    def test_hide_vertices_retains_lines_polygons_and_standalone_points(self):
        editor=self.editor
        editor.layers.clear()
        root=Path(self.temp.name)
        editor.layers[root/'edge.geo']={'text':'55.5;37.5;55.6;37.6;','visible':True}
        editor.layers[root/'area.tfl']={'text':'STATIC;WHITE;1;WHITE;\n55.5;37.5;\n55.6;37.6;\n55.5;37.6;','visible':True}
        editor.layers[root/'point.gts']={'text':'P1;TEST;55.5;37.5;','visible':True}
        editor.map_view=None
        editor.render()
        before=len(editor.canvas.find_withtag('vertex'))
        editor.show_vertices.set(False)
        editor.render()
        self.assertEqual(len(editor.canvas.find_withtag('vertex')),1)
        self.assertGreater(before,1)
        types=[editor.canvas.type(item) for item in editor.canvas.find_all()]
        self.assertIn('line',types)
        self.assertIn('polygon',types)
        self.assertTrue(editor.canvas.find_withtag('point_label'))
        editor.show_vertices.set(True)
        editor.render()
        self.assertEqual(len(editor.canvas.find_withtag('vertex')),before)

    def test_double_click_colour_scheme_accept_decline_and_restore(self):
        scheme = Path(self.temp.name)/'selected.CLR'
        scheme.write_text('RADARBACK=#112233\nCOAST=#445566', encoding='utf-8')
        original = dict(self.editor.scheme_colors)
        with patch.object(main.messagebox, 'askyesno', return_value=False) as question:
            self.editor.open_double_clicked_file(scheme)
        question.assert_called_once()
        self.assertEqual(self.editor.path, scheme.resolve())
        self.assertEqual(self.editor.scheme_colors, original)
        with patch.object(main.messagebox, 'askyesno', return_value=True):
            self.editor.open_double_clicked_file(scheme)
        self.assertEqual(self.editor.canvas.cget('background'), '#112233')
        self.assertEqual(self.editor.scheme_colors['COAST'], '#445566')
        with patch.object(main, 'read_colour_scheme', return_value={'RADARBACK': '#abcdef'}):
            self.editor.restore_default_scheme()
        self.assertEqual(self.editor.scheme_path, self.editor.default_scheme_path)
        self.assertEqual(self.editor.canvas.cget('background'), '#abcdef')
        with patch.object(main.messagebox, 'askyesno') as question:
            self.editor.open_double_clicked_file(self.b)
        question.assert_not_called()

    def test_sector_reference_preserves_default_scheme_and_empty_map(self):
        root=Path(self.temp.name)
        directory=root/'Include'/'TEST'
        directory.mkdir(parents=True)
        scheme=directory/'custom.clr'
        scheme.write_text('RADARBACK=$00112233\nCOAST=$00332211',encoding='utf-8')
        geo=directory/'edge.geo'
        geo.write_text('55.5;37.5;55.6;37.6;',encoding='utf-8')
        sector=root/'sector.isc'
        sector.write_text('[INFO]\n55\n37\n60\n25\n0\nTEST\n[COLORSCHEME]\nF;custom.clr\n[GEO]\nF;edge.geo',encoding='utf-8')
        self.assertTrue(self.editor.open_sector_path(sector))
        self.assertEqual(self.editor.scheme_path, Path(r'C:\Aurora\ColorSchemes\LEVLOGVINOV.clr'))
        self.assertEqual(self.editor.canvas.cget('background'),
                         self.editor.default_scheme_colors.get('RADARBACK', '#171717'))
        self.assertFalse(self.editor.layers)

    def test_scheme_line_aliases_and_def_polygon_colours(self):
        polygon='STATIC;<AIRPORT>;1;<AIRPORT>;\n55;37;\n55.1;37;\n55;37.1;'
        self.editor.scheme_colors['AIRPORT']='#3a6300'
        self.assertEqual(self.editor.check_file_syntax(Path('area.tfl'),polygon),[])
        self.assertTrue(any('Unknown colour' in p.message for p in
                            self.editor.check_file_syntax(Path('area.tfl'),polygon.replace('AIRPORT','MISSING_COLOR'))))
        root=Path(self.temp.name)
        scheme=root/'scheme.clr'
        scheme.write_text('COAST=$00332211\nTAXIWAYCENTER=$00665544\nAPRON=$00998877\nRADARBACK=$000C0C0C',encoding='utf-8')
        self.editor.scheme_colors=main.read_colour_scheme(scheme)
        self.assertEqual(self.editor.scheme_colors['COAST'],'#112233')
        self.editor.layers.clear()
        self.editor.update_layer_list()
        geo=root/'layout.geo'
        geo.write_text('55.5;37.5;55.6;37.6;TAXI_CENTER;',encoding='utf-8')
        self.editor.load(geo)
        lines=[i for i in self.editor.canvas.find_all() if self.editor.canvas.type(i)=='line']
        self.assertEqual(self.editor.canvas.itemcget(lines[0],'fill'),'#445566')
        definition=root/'colours.def'
        definition.write_text('CUSTOM;#abcdef;',encoding='utf-8')
        self.editor.load(definition)
        polygon=root/'apron.tfl'
        polygon.write_text('STATIC;CUSTOM;1;APRON;\n55.5;37.5;\n55.6;37.6;\n55.5;37.6;',encoding='utf-8')
        self.editor.load(polygon)
        item=next(i for i in self.editor.canvas.find_all() if self.editor.canvas.type(i)=='polygon')
        self.assertEqual(self.editor.canvas.itemcget(item,'fill'),'#abcdef')
        self.assertEqual(self.editor.canvas.itemcget(item,'outline'),'#778899')

    def test_unchanged_scene_keeps_canvas_items_and_large_sprites_selectable(self):
        self.editor.render()
        before=self.editor.canvas.find_all()
        self.editor.render()
        self.assertEqual(self.editor.canvas.find_all(),before)
        path=Path(self.temp.name)/'dense.gts'
        self.editor.layers.clear()
        self.editor.layers[path]={'text':'\n'.join(f'P{i};TEST;55.5;37.5;' for i in range(2100)),'visible':True}
        self.editor.map_view=None
        self.editor.render()
        images=[i for i in self.editor.canvas.find_withtag('vertex') if self.editor.canvas.type(i)=='image']
        self.assertTrue(images)
        timer=self.editor.marker_timer
        before=self.editor.canvas.find_all()
        self.editor.render()
        self.assertEqual(self.editor.marker_timer,timer)
        self.assertEqual(self.editor.canvas.find_all(),before)
        item=images[0]
        self.assertIn(item,self.editor.point_sources)
        with patch.object(self.editor,'render',wraps=self.editor.render) as redraw:
            self.editor.zoom(SimpleNamespace(x=50,y=50,delta=120))
            self.assertEqual(redraw.call_count,0)
        self.assertIsNone(self.editor.marker_timer)

    def test_single_isc_uses_its_info_directories_for_diagnostics(self):
        root=Path(self.temp.name)
        directory=root/'Include'/'USTV'
        directory.mkdir(parents=True)
        (directory/'ustv.fir').write_text('T;USTV;55.5;37.5;',encoding='utf-8')
        isc=root/'USTV.isc'
        isc.write_text('[INFO]\n55\n37\n60\n34\n0\nUSTV\n[ARTCC]\nF;ustv.fir',encoding='utf-8')
        self.editor.load(isc)
        self.assertFalse(any('File not found' in p.message for p in self.editor.problems[isc]))

    def test_ctrl_hover_and_coordinate_navigation(self):
        path=Path(self.temp.name)/'links.geo'
        path.write_text('N055.30.00.000;E037.30.00.000;N055.31.00.000;E037.31.00.000;',encoding='utf-8')
        self.editor.load(path)
        self.editor.remove_file_layer(path)
        with patch.object(self.editor.text,'index',return_value='1.20'), \
             patch.object(self.editor.text,'winfo_width',return_value=500), \
             patch.object(self.editor.text,'winfo_height',return_value=500):
            self.editor.update_link_hover(50,50,True)
            self.assertEqual(self.editor.text.cget('cursor'),'hand2')
            self.assertTrue(self.editor.text.tag_ranges('link_hover'))
            self.assertEqual(self.editor.follow_text_link(SimpleNamespace(x=50,y=50)),'break')
        self.assertIn(path,self.editor.layers)
        self.assertTrue(self.editor.layers[path]['visible'])
        self.assertIsNotNone(self.editor.map_view)
        self.editor.control_changed(False)
        self.assertEqual(self.editor.text.cget('cursor'),'xterm')
        self.assertFalse(self.editor.text.tag_ranges('link_hover'))

    def test_ctrl_click_file_reference_resolves_include_and_missing_file(self):
        root=Path(self.temp.name)
        directory=root/'Include'/'TEST'
        directory.mkdir(parents=True)
        target=directory/'coast.geo'
        target.write_text('55.5;37.5;55.6;37.6;',encoding='utf-8')
        isc=root/'sector.isc'
        isc.write_text('[INFO]\nTEST\n[GEO]\nF;coast.geo\nF;missing.geo',encoding='utf-8')
        self.editor.open_sector_path(isc)
        with patch.object(self.editor.text,'index',return_value='4.4'):
            self.assertEqual(self.editor.follow_file_reference(SimpleNamespace(x=0,y=0)),'break')
        self.assertEqual(self.editor.path,target)
        self.editor.load(isc)
        with patch.object(self.editor.text,'index',return_value='5.4'),patch.object(main.messagebox,'showerror') as error:
            self.editor.follow_file_reference(SimpleNamespace(x=0,y=0))
            self.assertIn('missing.geo',error.call_args[0][1])
        self.assertEqual(self.editor.path,isc)

    def test_hint_current_field_is_white_bold_without_heading(self):
        path=Path(self.temp.name)/'info.isc'
        path.write_text('[INFO]\n55\n37\n60',encoding='utf-8')
        self.editor.load(path)
        self.editor.text.mark_set('insert','4.2')
        with patch.object(self.editor.text,'bbox',return_value=(50,100,10,20)):
            self.editor.update_airport_hint()
        view=self.editor.format_hint_view
        self.assertEqual(view.get('current_field.first','current_field.last'),'VerticalRatio')
        self.assertEqual(view.tag_cget('current_field','foreground'),'#ffffff')
        self.assertIn('bold',view.tag_cget('current_field','font'))
        self.assertEqual(view.cget('foreground'),'#929292')
        self.assertTrue(view.get('1.0','end').startswith('Latitude\nLongitude\nVerticalRatio'))

    def test_general_syntax_colours_and_selection_priority(self):
        path=Path(self.temp.name)/'syntax.isc'
        path.write_text('[AIRPORT]\nUSTR;378;0;N057.10.06.000;E065.18.58.000;ROSHCHINO;\n[GEO]\nF;coast.geo\n// comment 123\n',encoding='utf-8')
        self.editor.load(path)
        self.assertIn('syntax_number',self.editor.text.tag_names('2.6'))
        self.assertNotIn('coordinate',self.editor.text.tag_names('2.6'))
        self.assertIn('coordinate',self.editor.text.tag_names('2.15'))
        self.assertIn('syntax_text',self.editor.text.tag_names(self.editor.text.search('ROSHCHINO','2.0')))
        self.assertIn('syntax_keyword',self.editor.text.tag_names('4.0'))
        self.assertIn('syntax_file',self.editor.text.tag_names('4.3'))
        self.assertIn('comment',self.editor.text.tag_names('5.5'))
        self.assertFalse('syntax_number' in self.editor.text.tag_names('5.11'))
        self.editor.text.tag_add('sel','2.0','2.end')
        self.editor.refresh()
        self.assertEqual(self.editor.text.tag_names('2.6')[-1],'sel')

    def test_format_template_insert_only_on_empty_line(self):
        path=Path(self.temp.name)/'points.fix'
        path.write_text('',encoding='utf-8')
        self.editor.load(path)
        with patch.object(self.editor.text,'bbox',return_value=(50,100,10,20)):
            self.editor.update_airport_hint()
            self.editor.insert_format_template()
            self.assertEqual(self.editor.content(),'FIX01;N055.00.00.000;E037.00.00.000;0;0;')
            original=self.editor.content()
            self.editor.insert_format_template()
            self.assertEqual(self.editor.content(),original)

    def test_language_switch_and_persistent_preferences(self):
        from i18n import Language
        self.assertEqual(self.editor.language.code,'en')
        self.editor.language_choice.set('Русский')
        self.editor.change_language()
        self.assertEqual(self.editor.tr('Open full sector'),'Открыть полный сектор')
        self.assertEqual(self.editor.mode_choice.get(),'Авто')
        self.assertEqual(Language(self.editor.language.path).code,'ru')
        self.assertIn('Минуты',self.editor.tr('Latitude: Minutes and seconds must be less than 60'))
        self.editor.mode_choice.set('Точки')
        self.editor.set_display_mode()
        self.assertEqual(self.editor.display_modes[self.a],'points')
        self.editor.language_choice.set('English')
        self.editor.change_language()
        self.assertEqual(self.editor.mode_choice.get(),'Points')
        self.assertEqual(Language(self.editor.language.path).code,'en')

    def test_popup_dismissal_and_error_selection_priority(self):
        path=Path(self.temp.name)/'airports.apt'
        path.write_text('UUUU;',encoding='utf-8')
        self.editor.load(path)
        self.editor.text.mark_set('insert','1.5')
        with patch.object(self.editor.text,'bbox',return_value=(50,100,10,20)):
            self.editor.update_airport_hint()
            self.assertIsNotNone(self.editor.airport_popup)
            self.editor.dismiss_airport_hint()
            self.editor.update_airport_hint()
            self.assertIsNone(self.editor.airport_popup)
        self.editor.text.tag_add('sel','1.0','1.4')
        self.editor.refresh()
        tags=self.editor.text.tag_names('1.1')
        self.assertEqual(tags[-1],'sel')
        self.editor.syntax_hint(SimpleNamespace(state=0x100))
        self.assertIsNone(self.editor.tooltip_timer)
        self.assertIsNone(self.editor.syntax_tooltip)

    def test_isc_airport_labels_syntax_and_format_hint(self):
        path=Path(self.temp.name)/'airports.isc'
        text='[AIRPORT]\nUSTR;378;0;N057.10.06.000;E065.18.58.000;ROSHCHINO(TYUMEN);\n\n[ATC]\nUSTR_TWR;119.800;'
        path.write_text(text,encoding='utf-8')
        self.editor.layers.clear()
        self.editor.update_layer_list()
        self.editor.load(path)
        labels=self.editor.canvas.find_withtag('point_label')
        self.assertEqual(len(labels),1)
        self.assertEqual(self.editor.canvas.itemcget(labels[0],'text'),'USTR — ROSHCHINO(TYUMEN)')
        self.assertTrue(self.editor.text.tag_ranges('airport_id'))
        self.assertTrue(self.editor.text.tag_ranges('airport_name'))
        self.editor.text.mark_set('insert','3.0')
        self.editor.update_airport_hint()
        self.assertTrue(self.editor.airport_hint_text.get().startswith('ICAO;Elevation;'))
        with patch.object(self.editor.text,'bbox',return_value=(50,100,10,20)):
            self.editor.update_airport_hint()
        self.assertIsNotNone(self.editor.airport_popup)
        self.editor.text.insert('3.0','USTR;')
        self.editor.update_airport_hint()
        self.assertEqual(self.editor.active_format_hint.fields[self.editor.active_format_hint.index][0],'Elevation')
        self.editor.text.mark_set('insert','5.0')
        self.editor.update_airport_hint()
        self.assertIsNone(self.editor.airport_popup)

    def test_fir_label_rendering_and_navigation(self):
        path=Path(self.temp.name)/'labels.fir'
        path.write_text('L;ULLL_E_CTR/Peterburg control;62.58333;46.16667;15;\nT;ULLL_M3_CTR;62.58333;46.16667;\nT;ULLL_M3_CTR;62.60000;43.31667;',encoding='utf-8')
        self.editor.layers.clear()
        self.editor.update_layer_list()
        self.editor.load(path)
        labels=self.editor.canvas.find_withtag('track_label')
        self.assertEqual(len(labels),1)
        item=labels[0]
        self.assertEqual(self.editor.canvas.itemcget(item,'text'),'ULLL_E_CTR/Peterburg control')
        self.assertEqual(len([i for i in self.editor.canvas.find_all() if self.editor.canvas.type(i)=='line']),1)
        x,y=self.editor.canvas.coords(item)
        self.editor.select_geometry(SimpleNamespace(x=x-self.editor.canvas.canvasx(0),y=y-self.editor.canvas.canvasy(0)))
        self.assertEqual(self.editor.text.get('selected.first','selected.last'),'62.58333;46.16667')
        self.assertEqual(self.editor.text.index('insert').split('.')[0],'1')

    def test_warning_tooltip_and_english_messages(self):
        self.editor.replace_content('BAD;N055.60.00.000;E037.30.00.000;')
        issue=check_syntax(Path('test.fix'),self.editor.content())[0]
        self.editor.show_syntax_tooltip(issue,100,100)
        self.assertIsNotNone(self.editor.syntax_tooltip)
        labels=[child.cget('text') for frame in self.editor.syntax_tooltip.winfo_children() for child in frame.winfo_children()]
        self.assertTrue(any('Syntax warning' in label for label in labels))
        self.assertTrue(any('Minutes and seconds' in label for label in labels))
        self.editor.hide_syntax_tooltip()
        self.assertIsNone(self.editor.syntax_tooltip)
        self.assertEqual(main.DISPLAY_MODES['Lines'],'lines')

    def test_layer_context_menu_selection_and_actions(self):
        event=SimpleNamespace(y=10,x_root=0,y_root=0)
        with patch.object(self.editor.layer_list,'identify_row',return_value='1'), patch.object(self.editor,'popup_context') as popup:
            self.editor.layer_context_menu(event)
            menu=popup.call_args[0][0]
            labels=[menu.entrycget(i,'label') for i in range(menu.index('end')+1) if menu.type(i)!='separator']
            self.assertIn('Open in editor',labels)
            self.assertIn('Remove selected from map',labels)
            self.assertIn('Add files to map…',labels)
            self.assertIn('Show / hide layer',labels)
            self.assertIn('Display',labels)
        self.assertEqual(self.editor.selected_layer_paths(),[self.b])
        self.editor.set_selected_visibility(False)
        self.assertFalse(self.editor.layers[self.b]['visible'])
        self.editor.set_selected_visibility(True)
        self.assertTrue(self.editor.layers[self.b]['visible'])
        self.editor.remove_file_layer(self.a)
        self.assertNotIn(self.a,self.editor.layers)
        self.assertTrue(self.a.exists())

    def test_missing_file_error_text_and_tree_clears_after_creation(self):
        root=Path(self.temp.name)
        isc=root/'sector.isc'
        isc.write_text('[GEO]\nF;absent.geo',encoding='utf-8')
        with patch.object(self.editor,'show_missing_files'):
            self.editor.open_sector_path(isc)
        self.editor.refresh()
        self.assertTrue(self.editor.text.tag_ranges('syntax_error'))
        self.assertIn('File not found',self.editor.problems[isc][0].message)
        node=next(n for n in self.editor.project_tree_nodes() if self.editor.tree.item(n,'values')[0]==str(isc))
        self.assertTrue(self.editor.tree.item(node,'image'))
        (root/'absent.geo').write_text('55.5;37.5;55.6;37.6;',encoding='utf-8')
        self.editor.refresh()
        self.assertEqual(self.editor.problems[isc],[])
        self.assertFalse(self.editor.text.tag_ranges('syntax_error'))
        self.assertFalse(self.editor.tree.item(node,'image'))

    def test_fir_mode_is_locked_but_custom_files_remain_editable(self):
        path=Path(self.temp.name)/'sector.fir'
        path.write_text('T;FIRST;55.5;37.5;\nT;FIRST;55.6;37.6;\nT;SECOND;56.5;38.5;\nT;SECOND;56.6;38.6;',encoding='utf-8')
        self.editor.load(path)
        self.assertEqual(str(self.editor.mode_box.cget('state')),'disabled')
        self.editor.mode_choice.set('Polygon')
        self.editor.set_display_mode()
        self.assertEqual(self.editor.mode_choice.get(),'Lines')
        shapes=main.display_geometry(path.read_text(),path,'polygon')
        self.assertEqual([len(s.vertices) for s in shapes],[2,2])
        self.assertTrue(all(not s.polygon for s in shapes))
        other=Path(self.temp.name)/'custom.txt'
        other.write_text('55.5;37.5;',encoding='utf-8')
        self.editor.load(other)
        self.assertEqual(str(self.editor.mode_box.cget('state')),'readonly')

    def test_autosave_without_backup_and_flush_on_navigation(self):
        self.editor.text.insert('end-1c','\n; first edit')
        self.editor.changed()
        self.assertIsNotNone(self.editor.autosave_timer)
        states=[]
        self.editor.save_status.trace_add('write',lambda *args:states.append(self.editor.save_status.get()))
        self.assertTrue(self.editor.autosave())
        self.assertIsNone(self.editor.autosave_timer)
        self.assertIn(b'first edit',self.a.read_bytes())
        self.assertFalse(Path(str(self.a)+'.bak').exists())
        self.assertIn('Project is saving…',states)
        self.assertEqual(self.editor.save_status.get(),'Project saved')
        self.editor.text.insert('end-1c','\n; second edit')
        self.assertTrue(self.editor.load(self.b))
        self.assertIn(b'second edit',self.a.read_bytes())
        self.assertFalse(Path(str(self.a)+'.bak').exists())
        self.assertTrue(self.editor.save())
        self.assertFalse(Path(str(self.b)+'.bak').exists())

    def test_autosave_external_conflict_preserves_unsaved_text(self):
        self.editor.text.insert('end-1c','\n; local edit')
        self.a.write_text('external change',encoding='utf-8')
        with patch.object(main.messagebox,'showerror') as popup:
            self.assertFalse(self.editor.autosave())
            popup.assert_not_called()
        self.assertEqual(self.a.read_text(),'external change')
        self.assertIn('local edit',self.editor.content())
        self.assertNotEqual(self.editor.content(),self.editor.original)

    def test_project_tree_excludes_unmentioned_sectors_and_folders(self):
        root=Path(self.temp.name)
        own=root/'Include'/'USTV'
        other=root/'Include'/'ULLL'
        own.mkdir(parents=True)
        other.mkdir()
        (own/'local.geo').write_text('55.5;37.5;',encoding='utf-8')
        (own/'extra.txi').write_text('A;USTV;55.5;37.5;',encoding='utf-8')
        (other/'foreign.geo').write_text('60.5;30.5;',encoding='utf-8')
        (root/'ULLL.isc').write_text('[INFO]',encoding='utf-8')
        (root/'update.ini').write_text('test',encoding='utf-8')
        isc=root/'USTV.isc'
        isc.write_text('[INFO]\nUSTV\n[GEO]\nF;local.geo',encoding='utf-8')
        self.assertTrue(self.editor.open_sector_path(isc))
        paths=set()
        def visit(parent=''):
            for node in self.editor.tree.get_children(parent):
                paths.add(Path(self.editor.tree.item(node,'values')[0]))
                visit(node)
        visit()
        self.assertIn(own/'extra.txi',paths)
        self.assertIn(own/'local.geo',paths)
        self.assertIn(isc,paths)
        self.assertNotIn(root/'ULLL.isc',paths)
        self.assertNotIn(other,paths)
        self.assertNotIn(root/'update.ini',paths)
        self.assertEqual(self.editor.layers,{})
        self.assertEqual(self.editor.point_sources,{})

    def test_isc_project_recursive_loading_and_creation(self):
        root = Path(self.temp.name)
        directory = root/'Include'/'TEST'
        directory.mkdir(parents=True)
        isc = root/'sector.isc'
        isc.write_text('[INFO]\nTEST;TEST\\airports\n[GEO]\nF;layout.geo\nF;missing.geo\n',encoding='utf-8')
        geo = directory/'layout.geo'
        geo.write_text('F;nested.txi\n55.5;37.5;55.6;37.6;',encoding='utf-8')
        txi = directory/'nested.txi'
        txi.write_text('F;TEST;55.5;37.5;\nF;layout.geo',encoding='utf-8')
        files, missing = discover_sector(isc,isc.read_text())
        self.assertEqual(set(files),{isc,geo,txi})
        self.assertEqual(len(missing),1)
        with patch.object(self.editor,'show_missing_files'):
            self.assertTrue(self.editor.open_sector_path(isc))
        self.assertEqual(self.editor.folder,root)
        self.assertEqual(self.editor.layers,{})
        self.assertEqual(self.editor.project_files,{isc,geo,txi})
        self.assertEqual(self.editor.point_sources,{})
        self.assertEqual(self.editor.display_modes[geo],'lines')
        self.assertEqual(self.editor.display_modes[txi],'points')
        with patch.object(main.simpledialog,'askstring',return_value='new_folder'):
            self.editor.create_folder()
        self.assertTrue((root/'new_folder').is_dir())
        with patch.object(main.simpledialog,'askstring',return_value='new.geo'):
            self.editor.create_file()
        self.assertEqual(self.editor.path,root/'new.geo')
        self.assertEqual((root/'new.geo').read_bytes(),b'')
        with patch.object(main.simpledialog,'askstring',return_value='../escape'), patch.object(main.messagebox,'showerror'):
            self.assertIsNone(self.editor.creation_target('Create'))

    def test_color_highlighting_and_stale_tags_removed(self):
        self.editor.replace_content('A=clBlack\nB=clWhite\nC=clRed\nD=$00A60000\nE=#12ab34\nF=#f00\nG=$FFBABABA\nH=clUnknown')
        expected = {'color_000000':'#000000','color_ffffff':'#ffffff','color_ff0000':'#ff0000',
                    'color_0000a6':'#0000a6','color_12ab34':'#12ab34','color_bababa':'#bababa'}
        for tag,color in expected.items():
            self.assertEqual(self.editor.text.tag_cget(tag,'background'),color)
            self.assertTrue(self.editor.text.tag_ranges(tag))
        self.assertEqual(self.editor.text.tag_cget('color_000000','foreground'),'#ffffff')
        self.assertEqual(self.editor.text.tag_cget('color_ffffff','foreground'),'#000000')
        self.editor.replace_content('A=#00ff00')
        self.assertEqual(self.editor.color_tags,{'color_00ff00'})
        self.assertNotIn('color_ff0000',self.editor.text.tag_names())

    def test_large_marker_draw_is_incremental_and_cancelled_on_redraw(self):
        path = Path(self.temp.name)/'many.gts'
        text = '\n'.join(f'P{i};TEST;55.5;37.5;' for i in range(2500))
        self.editor.layers.clear()
        self.editor.update_layer_list()
        self.editor.layers[path]={'text':text,'visible':True}
        self.editor.map_view=None
        self.editor.render()
        self.assertEqual(len(self.editor.canvas.find_withtag('point_label')),1000)
        self.assertIsNotNone(self.editor.marker_timer)
        self.editor.layers[path]['visible']=False
        self.editor.render()
        self.assertIsNone(self.editor.marker_timer)
        self.assertEqual(len(self.editor.point_sources),0)

    def test_geometry_cached_and_invalidated_by_edits_and_modes(self):
        self.editor.render()
        with patch.object(main,'display_geometry', wraps=main.display_geometry) as parser:
            self.editor.render()
            self.assertEqual(parser.call_count,0)
            self.editor.text.insert('end-1c','\n55.8;37.8;')
            self.editor.render()
            self.assertEqual(parser.call_count,1)
            self.editor.display_modes[self.a]='points'
            self.editor.render()
            self.assertEqual(parser.call_count,2)

    def test_offscreen_points_culled_and_wheel_events_coalesced(self):
        self.editor.render()
        f,s,ox,oy=self.editor.map_view
        self.editor.map_view=(f,s,ox+100000,oy+100000)
        self.editor.render()
        self.assertEqual(len(self.editor.point_sources),0)
        self.editor.fit_map()
        with patch.object(self.editor,'render', wraps=self.editor.render) as render:
            for _ in range(20):
                self.editor.zoom(SimpleNamespace(x=30,y=30,delta=120))
            self.assertEqual(render.call_count,0)
            self.assertIsNotNone(self.editor.render_timer)
            self.editor.render()
            self.assertIsNone(self.editor.render_timer)

    def test_extension_defaults_and_named_points(self):
        for suffix, mode in (('.geo','lines'),('.tfl','polygon'),('.txi','points'),('.gts','points')):
            with self.subTest(suffix=suffix):
                path = Path(self.temp.name)/('airport'+suffix)
                path.write_text('A1;USTJ;N056.40.07.388;E066.15.01.036;\nB2;USTJ;N056.40.08.388;E066.15.02.036;\nC3;USTJ;N056.40.09.388;E066.15.03.036;',encoding='utf-8')
                self.editor.layers.clear()
                self.editor.update_layer_list()
                self.assertTrue(self.editor.load(path))
                self.assertEqual(self.editor.display_modes[path],mode)
                items = self.editor.canvas.find_all()
                if mode == 'polygon':
                    self.assertTrue(any(self.editor.canvas.type(i)=='polygon' for i in items))
                if suffix in ('.txi','.gts'):
                    labels = self.editor.canvas.find_withtag('point_label')
                    self.assertEqual([self.editor.canvas.itemcget(i,'text') for i in labels], ['A1','B2','C3'])
                    self.assertFalse(any(self.editor.canvas.type(i) in ('line','polygon') for i in items))
                    marker = next(i for i in items if self.editor.canvas.type(i)=='oval')
                    x1,y1,x2,y2 = self.editor.canvas.coords(marker)
                    self.editor.select_geometry(SimpleNamespace(x=(x1+x2)/2-self.editor.canvas.canvasx(0), y=(y1+y2)/2-self.editor.canvas.canvasy(0)))
                    self.assertEqual(self.editor.text.get('selected.first','selected.last'),'N056.40.07.388;E066.15.01.036')

    def test_geo_lines_above_other_layer_fills_and_manual_mode_preserved(self):
        self.editor.layers.clear()
        self.editor.update_layer_list()
        self.editor.add_layers([self.b,self.a])
        self.assertEqual(self.editor.display_modes[self.b], 'lines')
        items = list(self.editor.canvas.find_all())
        polygons = [items.index(i) for i in items if self.editor.canvas.type(i)=='polygon']
        lines = [items.index(i) for i in items if self.editor.canvas.type(i)=='line']
        self.assertLess(max(polygons), min(lines))
        self.editor.load(self.b)
        self.editor.mode_choice.set('Points')
        self.editor.set_display_mode()
        self.editor.load(self.b)
        self.assertEqual(self.editor.display_modes[self.b], 'lines')
        self.editor.add_layers([self.b])
        self.assertEqual(self.editor.display_modes[self.b], 'lines')

    def test_open_adds_layer_and_removed_active_file_stays_off_map(self):
        self.assertIn(self.a, self.editor.layers)
        self.editor.layer_list.selection_set('0')
        self.editor.remove_layers()
        self.assertEqual(self.editor.path, self.a)
        self.editor.refresh()
        self.assertEqual({p for p,v in self.editor.point_sources.values()}, {self.b})
        self.editor.focus_coordinate()
        self.assertNotIn(self.a, self.editor.layers)
        self.assertTrue(self.editor.save())
        self.assertNotIn(self.a, self.editor.layers)
        self.assertTrue(self.editor.load(self.a))
        self.assertTrue(self.editor.layers[self.a]['visible'])
        self.assertEqual({p for p,v in self.editor.point_sources.values()}, {self.a,self.b})

    def test_hidden_active_layer_and_cancelled_open(self):
        self.editor.layer_list.selection_set('0')
        self.editor.toggle_layers()
        self.editor.refresh()
        self.assertEqual({p for p,v in self.editor.point_sources.values()}, {self.b})
        self.editor.focus_coordinate()
        self.assertFalse(self.editor.layers[self.a]['visible'])
        missing = Path(self.temp.name)/'new.txt'
        missing.write_text('55.5;37.5;', encoding='utf-8')
        self.editor.text.insert('end-1c','\n; modified')
        with patch.object(self.editor,'autosave',return_value=False), patch.object(main.messagebox,'askyesnocancel',return_value=None):
            self.assertFalse(self.editor.load(missing))
        self.assertNotIn(missing,self.editor.layers)
        with patch.object(main.messagebox,'askyesnocancel',return_value=False):
            self.assertTrue(self.editor.load(self.a))
        self.assertTrue(self.editor.layers[self.a]['visible'])

    def test_distant_geo_sections_focus_and_zoom_survive_redraw(self):
        path = Path(self.temp.name)/'roads.geo'
        rows = ['N056.40.07.388;E066.15.01.036;N056.40.07.431;E066.15.01.041;TAXI_CENTER;',
                'N062.55.13.767;E152.25.18.089;N062.55.13.807;E152.25.17.982;TAXI_CENTER;']
        path.write_text('\n'.join(rows), encoding='utf-8')
        self.editor.layers.clear()
        self.editor.update_layer_list()
        self.editor.load(path)
        self.assertEqual(len(self.editor.point_sources), 4)
        self.assertEqual(len([i for i in self.editor.canvas.find_all() if self.editor.canvas.type(i)=='line']), 2)
        fitted = self.editor.map_view[1]
        self.editor.text.mark_set('insert', '1.0')
        self.editor.focus_coordinate()
        self.assertGreater(self.editor.map_view[1], fitted*1000)
        first = next(i for i,(p,v) in self.editor.point_sources.items() if v.line==1 and v.start==0)
        bounds = self.editor.canvas.coords(first)
        self.assertAlmostEqual((bounds[0]+bounds[2])/2, max(100,self.editor.canvas.winfo_width())/2)
        self.editor.zoom(SimpleNamespace(x=50,y=50,delta=120))
        zoomed = self.editor.map_view
        self.editor.refresh()
        self.assertEqual(self.editor.map_view, zoomed)
        self.editor.text.mark_set('insert', '2.0')
        self.editor.focus_coordinate()
        vertex = self.click(path,2)
        self.assertEqual(self.editor.text.get('selected.first','selected.last'), vertex.literal)
        self.editor.fit_map()
        self.assertAlmostEqual(self.editor.map_view[1], fitted)

    def test_screenshot_format_all_modes_and_selection(self):
        path = Path(self.temp.name)/'USTV-Fixes.txt'
        text = '15THR;65.44830;72.73264;1;\n15THR_;58.05841;68.41611;1;\n19THR;58.05841;68.26879;1;'
        path.write_text(text, encoding='utf-8')
        self.editor.layers.clear()
        self.editor.update_layer_list()
        self.editor.load(path)
        for label, kind in [('Points',None),('Lines','line'),('Polygon','polygon')]:
            with self.subTest(mode=label):
                self.editor.mode_choice.set(label)
                self.editor.set_display_mode()
                self.assertEqual(len(self.editor.point_sources),3)
                types = [self.editor.canvas.type(i) for i in self.editor.canvas.find_all()]
                if kind:
                    self.assertIn(kind,types)
                v = self.click(path,1)
                self.assertEqual(self.editor.text.get('selected.first','selected.last'),'65.44830;72.73264')

    def test_independent_modes_and_current_file(self):
        self.editor.layer_list.selection_set('0')
        self.editor.mode_choice.set('Points')
        self.editor.set_display_mode()
        self.assertEqual(self.editor.display_modes[self.a], 'points')
        self.assertEqual(len([i for i in self.editor.canvas.find_all() if self.editor.canvas.type(i)=='polygon']), 0)
        self.assertEqual(len(self.editor.point_sources), 8)
        self.editor.add_layers([self.a])
        self.assertEqual(self.editor.display_modes[self.a], 'points')
        self.editor.load(self.b)
        self.editor.mode_choice.set('Lines')
        self.editor.set_display_mode()
        self.assertEqual(self.editor.display_modes[self.b], 'lines')
        self.assertEqual(self.editor.display_modes[self.a], 'points')
        vertex = self.click(self.a,4)
        self.assertEqual(self.editor.text.get('selected.first','selected.last'), vertex.literal)
        self.assertEqual(self.editor.mode_choice.get(), 'Points')

    def test_select_all_layers_and_text_with_russian_key(self):
        self.editor.select_all(SimpleNamespace(widget=self.editor.layer_list, keysym='Cyrillic_ef', keycode=65))
        self.assertEqual(set(self.editor.selected_layer_paths()), {self.a, self.b})
        self.editor.select_all(SimpleNamespace(widget=self.editor.text, keysym='a', keycode=65))
        self.assertEqual(self.editor.text.get('sel.first', 'sel.last'), self.editor.content())
        self.editor.remove_layers()
        self.assertEqual(self.editor.layers, {})

    def test_clipboard_shortcuts_with_russian_layout(self):
        text=self.editor.text
        text.delete('1.0','end')
        text.insert('1.0','ABC DEF')
        text.tag_add('sel','1.0','1.3')
        copy=SimpleNamespace(widget=text,keysym='Cyrillic_es',keycode=67)
        self.assertEqual(self.editor.edit_shortcut(copy),'break')
        self.assertEqual(self.root.clipboard_get(),'ABC')
        text.tag_remove('sel','1.0','end')
        text.mark_set('insert','end-1c')
        paste=SimpleNamespace(widget=text,keysym='Cyrillic_em',keycode=86)
        self.assertEqual(self.editor.edit_shortcut(paste),'break')
        self.assertEqual(text.get('1.0','end-1c'),'ABC DEFABC')
        text.tag_add('sel','1.0','1.3')
        self.editor.edit_shortcut(SimpleNamespace(widget=text,keysym='x',keycode=88))
        self.assertEqual(text.get('1.0','end-1c'),' DEFABC')
        self.assertIsNone(self.editor.edit_shortcut(SimpleNamespace(widget=text,keysym='s',keycode=83)))

    def test_undo_shortcut_with_russian_layout(self):
        text=self.editor.text
        text.delete('1.0','end')
        text.insert('1.0','ABC')
        text.edit_reset()
        text.insert('end-1c',' DEF')
        event=SimpleNamespace(widget=text,keysym='Cyrillic_ya',keycode=90)
        self.assertEqual(self.editor.edit_shortcut(event),'break')
        self.assertEqual(text.get('1.0','end-1c'),'ABC')
        self.assertEqual(self.editor.edit_shortcut(event),'break')
        self.assertEqual(text.get('1.0','end-1c'),'ABC')
        text.insert('end-1c','!')
        self.editor.edit_shortcut(SimpleNamespace(widget=text,keysym='z',keycode=90))
        self.assertEqual(text.get('1.0','end-1c'),'ABC')

    def test_shift_inserts_uppercase_without_intercepting_navigation(self):
        text=self.editor.text
        text.delete('1.0','end')
        for char in ('A','Я'):
            event=SimpleNamespace(widget=text,state=1,char=char)
            self.assertEqual(self.editor.shift_text_input(event),'break')
        self.assertEqual(text.get('1.0','end-1c'),'A')
        text.tag_add('sel','1.0','1.1')
        self.editor.shift_text_input(SimpleNamespace(widget=text,state=9,char='B'))
        self.assertEqual(text.get('1.0','end-1c'),'B')
        for char in ('!','Ф'):
            self.assertEqual(self.editor.shift_text_input(SimpleNamespace(widget=text,state=9,char=char)),'break')
        self.assertEqual(text.get('1.0','end-1c'),'B!')
        for char in ('','\t','\r'):
            self.assertIsNone(self.editor.shift_text_input(SimpleNamespace(widget=text,state=1,char=char)))
        self.assertIsNone(self.editor.shift_text_input(SimpleNamespace(widget=text,state=0x20001,char='a')))
        with patch.object(self.editor,'edit_shortcut',return_value='break') as shortcut:
            event=SimpleNamespace(widget=text,state=5,char='')
            self.assertEqual(self.editor.shift_text_input(event),'break')
            shortcut.assert_called_once_with(event)

    def test_non_ascii_typing_and_paste_are_filtered(self):
        text=self.editor.text
        text.delete('1.0','end')
        for char in ('я','Я','é','中','😀'):
            self.assertEqual(self.editor.filter_text_input(SimpleNamespace(char=char)),'break')
        for char in ('a','Z','1',';','!',' ','\t','\r','\x08',''):
            self.assertIsNone(self.editor.filter_text_input(SimpleNamespace(char=char)))
        self.root.clipboard_clear()
        self.root.clipboard_append('ABCя;123!é\r\nNEXT\t😀')
        text.event_generate('<<Paste>>')
        self.assertEqual(text.get('1.0','end-1c'),'ABC;123!\nNEXT\t')
        text.tag_add('sel','1.0','1.3')
        # Completely forbidden input must preserve the selection and text.
        self.root.clipboard_clear()
        self.root.clipboard_append('русский')
        text.event_generate('<<Paste>>')
        self.assertEqual(text.get('sel.first','sel.last'),'ABC')
        self.assertEqual(text.get('1.0','end-1c'),'ABC;123!\nNEXT\t')

    def test_layer_actions_are_in_menus(self):
        left = self.editor.layer_list.master
        labels=[w.cget('text') for w in left.winfo_children() if isinstance(w,main.ttk.Button)]
        for label in ('Add selected to map','Add files to map…','Show / hide layer','Remove selected layers'):
            self.assertNotIn(self.editor.tr(label),labels)
        self.assertEqual(self.editor.mode_box.winfo_manager(),'')
        event=SimpleNamespace(y=0,x_root=0,y_root=0)
        with patch.object(self.editor.layer_list,'identify_row',return_value=''), patch.object(self.editor,'popup_context') as popup:
            self.editor.layer_context_menu(event)
            menu=popup.call_args[0][0]
            self.assertEqual(menu.entrycget(0,'label'),'Add files to map…')
            with patch.object(self.editor,'add_layers') as add:
                with patch.object(main.filedialog,'askopenfilenames',return_value=[str(self.b)]):
                    menu.invoke(0)
                add.assert_called_once()

    def test_syntax_check_and_problem_button_use_current_file(self):
        self.editor.check_file_syntax(self.b, 'BAD;')
        self.assertTrue(self.editor.problems[self.b])
        with patch.object(self.editor, 'refresh_project_tree') as scan:
            self.editor.validate()
        scan.assert_not_called()
        self.assertEqual(self.editor.problem_count.get(),
                         f'Problems: {len(self.editor.problems[self.a])}')
        self.assertTrue(all(path == self.a for path, issue in self.editor.problem_targets.values()))
        self.editor.load(self.b)
        self.editor.show_problems()
        self.assertEqual(self.editor.problem_count.get(),
                         f'Problems: {len(self.editor.problems[self.b])}')
        self.assertTrue(all(path == self.b for path, issue in self.editor.problem_targets.values()))

    def test_sector_check_lists_sector_files_and_switches_back(self):
        self.editor.project_files = {self.a, self.b}
        self.editor.check_file_syntax(self.b, 'BAD;')
        unrelated = Path(self.temp.name)/'unrelated.fix'
        self.editor.check_file_syntax(unrelated, 'BAD;')
        with patch.object(self.editor, 'refresh_project_tree') as scan:
            self.editor.validate_sector()
        scan.assert_called_once_with()
        paths = {path for path, issue in self.editor.problem_targets.values()}
        self.assertIn(self.b, paths)
        self.assertNotIn(unrelated, paths)
        self.editor.show_problems()
        self.assertTrue(all(path == self.a for path, issue in self.editor.problem_targets.values()))
        self.assertEqual(self.editor.problem_window.title(), 'File problems')

    def test_quick_fix_semicolon_preserves_comment_and_supports_undo(self):
        self.editor.load(self.b)
        value = '55.5;37.5;55.6;37.6   // keep comment\n'
        self.editor.replace_content(value)
        self.editor.validate()
        node = next(n for n, (_, p) in self.editor.problem_targets.items()
                    if p.message == 'A data row must end with a semicolon')
        self.editor.problem_list.selection_set(node)
        self.editor.update_quick_fix()
        self.assertEqual(str(self.editor.quick_fix_button['state']), 'normal')
        self.editor.fix_selected_problem()
        self.assertEqual(self.editor.content(), '55.5;37.5;55.6;37.6;   // keep comment\n')
        self.assertFalse(any(p.message == 'A data row must end with a semicolon'
                             for p in self.editor.problems[self.b]))
        self.editor.text.edit_undo()
        self.assertEqual(self.editor.content(), value)

    def test_quick_fix_sector_opens_target_file(self):
        self.b.write_text('55.5;37.5;55.6;37.6', encoding='utf-8')
        self.editor.project_files = {self.a, self.b}
        self.editor.check_file_syntax(self.b, self.b.read_text())
        self.editor.show_problems(sector=True)
        node = next(n for n, (path, p) in self.editor.problem_targets.items()
                    if path == self.b and p.message == 'A data row must end with a semicolon')
        self.editor.problem_list.selection_set(node)
        self.editor.fix_selected_problem()
        self.assertEqual(self.editor.path, self.b)
        self.assertEqual(self.editor.content(), '55.5;37.5;55.6;37.6;')

    def test_quick_fix_disabled_for_other_diagnostics(self):
        self.editor.load(self.b)
        self.editor.replace_content('BAD;')
        self.editor.validate()
        self.editor.problem_list.selection_set(next(iter(self.editor.problem_targets)))
        self.editor.update_quick_fix()
        self.assertEqual(str(self.editor.quick_fix_button['state']), 'disabled')
        self.editor.fix_selected_problem()
        self.assertEqual(self.editor.content(), 'BAD;')

    def setUp(self):
        self.root = tk.Tk()
        self.root.withdraw()
        self.temp = tempfile.TemporaryDirectory()
        self.editor = main.Editor(self.root, settings_path=Path(self.temp.name)/'settings.json')
        self.a = Path(self.temp.name)/'airport.plf'
        self.b = Path(self.temp.name)/'taxi.geo'
        self.a.write_text(POLYGON, encoding='utf-8')
        self.b.write_text('N055.32.00.000;E037.32.00.000;N055.33.00.000;E037.33.00.000;', encoding='utf-8')
        self.editor.load(self.a)
        self.editor.add_layers([self.a,self.b])

    def tearDown(self):
        self.editor.hide_editor_popups()
        self.root.update_idletasks()
        self.root.destroy()
        self.temp.cleanup()

    def click(self, path, line, vertex_number=0):
        matches = [(item,v) for item,(p,v) in self.editor.point_sources.items() if p == path and v.line == line]
        item, vertex = matches[vertex_number]
        x1,y1,x2,y2 = self.editor.canvas.coords(item)
        e = SimpleNamespace(x=(x1+x2)/2-self.editor.canvas.canvasx(0), y=(y1+y2)/2-self.editor.canvas.canvasy(0))
        self.editor.select_geometry(e)
        return vertex

    def test_fills_and_selection_across_layers_after_zoom(self):
        self.assertEqual(len([i for i in self.editor.canvas.find_all() if self.editor.canvas.type(i)=='polygon']),2)
        self.assertEqual(len(self.editor.point_sources),8)
        self.editor.zoom(SimpleNamespace(x=30,y=30,delta=120))
        vertex = self.click(self.a,4)
        self.assertEqual(self.editor.text.get('selected.first','selected.last'),vertex.literal)
        vertex = self.click(self.b,1,1)
        self.assertEqual(self.editor.path,self.b)
        self.assertEqual(self.editor.text.get('selected.first','selected.last'),vertex.literal)
        vertex = self.click(self.a,7)
        self.assertEqual(self.editor.text.get('selected.first','selected.last'),'55.6;37.6')

    def test_cancel_navigation_and_empty_click(self):
        self.editor.text.insert('end-1c','\n; edit')
        with patch.object(self.editor,'autosave',return_value=False), patch.object(main.messagebox,'askyesnocancel',return_value=None):
            self.click(self.b,1)
        self.assertEqual(self.editor.path,self.a)
        self.editor.select_geometry(SimpleNamespace(x=-500,y=-500))
        self.assertEqual(self.editor.text.tag_ranges('selected'),())

if __name__ == '__main__':
    unittest.main()
