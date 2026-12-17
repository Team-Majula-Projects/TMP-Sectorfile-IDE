using System.Text;
using System.Text.Json;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static int passed, failed;
    static string? testFilter;
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static void Near(double actual, double expected, double tolerance = 1e-8) => Check(Math.Abs(actual - expected) < tolerance, $"{actual} != {expected}");
    static void Run(string name, Action test) { if (testFilter != null && !name.Contains(testFilter, StringComparison.OrdinalIgnoreCase)) return; try { test(); passed++; Console.WriteLine("PASS " + name); } catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); } }
    [STAThread]
    static int Main(string[] args)
    {
        BackupStore.Root = Path.Combine(Path.GetTempPath(),"tmp-sector-test-backups-" + Guid.NewGuid().ToString("N"));
        if (args.FirstOrDefault() == "--recovery-crash-child") return RunRecoveryCrashChild(args);
        if (args.Contains("--performance")) return RunPerformanceTests();
        if (args.Contains("--close-performance")) return RunClosePerformanceTests();
        if (args.Contains("--style-preview")) return RunStylePreview(args.Contains("--ru"), args.Contains("--compact"),args.Contains("--problems"));
        int filterIndex = Array.IndexOf(args, "--filter"); if (filterIndex >= 0 && filterIndex + 1 < args.Length) testFilter = args[filterIndex + 1];
        Application.ThreadException += (_, e) => { failed++; Console.WriteLine("FAIL UI asynchronous exception: " + e.Exception); };
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Theme.EnableNativeDarkMode();
        using var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "compatibility.json"))); var fixtures = data.RootElement;
        foreach (var item in fixtures.GetProperty("coordinates").EnumerateArray())
        {
            string text = item.GetProperty("text").GetString()!; Run("coordinates " + text, () =>
            {
                var expected = item.GetProperty("pairs").EnumerateArray().ToArray(); var actual = Coordinates.Pairs(text, 7, 100); Check(actual.Count == expected.Length, $"pairs {actual.Count} != {expected.Length}");
                for (int i = 0; i < actual.Count; i++) { var p = expected[i].EnumerateArray().ToArray(); Near(actual[i].Point.Lon, p[0].GetDouble()); Near(actual[i].Point.Lat, p[1].GetDouble()); Check(actual[i].Column == p[2].GetInt32() && actual[i].Length == p[3].GetInt32() - p[2].GetInt32(), "source span"); Check(actual[i].Offset == 100 + actual[i].Column && actual[i].Line == 7, "line offset"); }
            });
        }
        var refs = fixtures.GetProperty("references").EnumerateObject().ToDictionary(p => p.Name, p => new GeoPoint(p.Value[0].GetDouble(), p.Value[1].GetDouble()));
        foreach (var item in fixtures.GetProperty("geometry").EnumerateArray()) Run("geometry " + item.GetProperty("path").GetString() + "/" + item.GetProperty("mode").GetString(), () =>
        {
            var actual = Geometry.Parse(item.GetProperty("text").GetString()!, item.GetProperty("path").GetString()!, refs, item.GetProperty("mode").GetString()!); var expected = item.GetProperty("shapes").EnumerateArray().ToArray(); Check(actual.Count == expected.Length, $"shapes {actual.Count} != {expected.Length}");
            for (int i = 0; i < actual.Count; i++) { var a = actual[i]; var e = expected[i]; Check(a.Polygon == e.GetProperty("polygon").GetBoolean(), "polygon"); Check(a.Label == e.GetProperty("label").GetString(), "label"); var points = e.GetProperty("points").EnumerateArray().ToArray(); Check(a.Vertices.Count == points.Length, $"vertices {a.Vertices.Count} != {points.Length}"); for (int j = 0; j < points.Length; j++) { Near(a.Vertices[j].Point.Lon, points[j][0].GetDouble()); Near(a.Vertices[j].Point.Lat, points[j][1].GetDouble()); Check(a.Vertices[j].Line == points[j][2].GetInt32(), "line"); } }
        });
        foreach (var item in fixtures.GetProperty("pz").EnumerateArray()) Run("PZ90 " + item.GetProperty("point"), () => { var p = item.GetProperty("point"); var result = Conversion.Pz90ToWgs84(new(p[0].GetDouble(), p[1].GetDouble())); Near(result.Lon, item.GetProperty("result")[0].GetDouble()); Near(result.Lat, item.GetProperty("result")[1].GetDouble()); });
        foreach (var item in fixtures.GetProperty("colors").EnumerateArray()) Run("color " + item.GetProperty("token").GetString(), () => Check(Formats.ColorValue(item.GetProperty("token").GetString()!)?.ToLowerInvariant() == item.GetProperty("value").GetString()?.ToLowerInvariant(), "colour mismatch"));
        Run("converters formats", () =>
        {
            string expected = "N055.30.00.000;E037.30.00.000;\n"; Check(Conversion.ConvertCoordinates("55.5;37.5\n55,5;37,5") == expected + expected, "batch"); Check(Conversion.ConvertCoordinates("553000N;0373000E;") == expected, "compact"); Check(Conversion.ConvertCoordinates("{\"type\":\"Point\",\"coordinates\":[37.5,55.5]}") == expected, "GeoJSON"); Check(Conversion.ParseInput("LINESTRING (37.5 55.5, 37.6 55.6)").Count == 2, "WKT");
        });
        Run("holding geometry directions dimensions and serialization", () =>
        {
            var fix = new GeoPoint(37.5, 55.5);
            var right = Figures.HoldingPattern(fix, 0, 0, 7408, 1852, true);
            var left = Figures.HoldingPattern(fix, 0, 0, 7408, 1852, false);
            Check(right.Count == 75 && right[0] == fix && right[^1] == fix, "closed racetrack at fix");
            Check(right[36].Lon < fix.Lon && left[36].Lon > fix.Lon, "right and left turns are on correct side of inbound leg");
            Near(Coordinates.BearingDistance(right[36], right[37]).Distance, 7408, 10);
            Near(Coordinates.BearingDistance(right[^2], fix).Distance, 7408, .1);
            var rotated = Figures.HoldingPattern(fix, 75, 15, 7408, 1852, true);
            Near(Coordinates.BearingDistance(fix, rotated[^2]).Bearing, 90, .001);
            foreach (bool tfl in new[] { false, true }) foreach (bool dashed in new[] { false, true })
            {
                string drawing = Figures.HoldingDrawing(fix, 0, 0, 7408, 1852, true, true, dashed, 370.4, 185.2, tfl, "AIRPORT");
                string path = tfl ? "holding.tfl" : "holding.geo";
                Check(!Diagnostics.Check(path, drawing).Any(), "valid holding export");
                Check(Geometry.Parse(drawing, path).All(s => s.Vertices.Count == 2), "unfilled contour and arrow segments");
                Check(Geometry.Objects(Geometry.WrapObject(drawing)).Count == 1, "single transformable object");
            }
            foreach (double invalid in new[] { -1d, double.NaN, double.PositiveInfinity })
            {
                bool rejected = false;
                try { Figures.HoldingPattern(fix, 0, 0, invalid, 1852, true); } catch (FormatException) { rejected = true; }
                Check(rejected, "invalid dimensions rejected");
            }
        });
        Run("runway marking templates geometry exports and validation", () =>
        {
            var anchor = new GeoPoint(37.5, 55.5);
            foreach (var kind in Enum.GetValues<RunwayMarkingKind>())
            {
                var options = RunwayMarkingOptions.Defaults(kind);
                var polygons = RunwayMarkings.Polygons(anchor, 0, options);
                Check(polygons.Count > 0 && polygons.All(p => p.Count >= 3 && p.All(v => v.IsValid)), "valid marking polygons: " + kind);
                var rotated = RunwayMarkings.Polygons(anchor, 90, options);
                for (int i = 0; i < polygons.Count; i++) for (int j = 0; j < polygons[i].Count; j++)
                {
                    var expected = Coordinates.Rotate(polygons[i][j], anchor, 90);
                    Near(rotated[i][j].Lon, expected.Lon); Near(rotated[i][j].Lat, expected.Lat);
                }
                foreach (bool tfl in new[] { true, false })
                {
                    string drawing = RunwayMarkings.Drawing(anchor, 36, options, tfl, tfl ? "#FFFFFF" : "AIRPORT");
                    string path = tfl ? "marking.tfl" : "marking.geo";
                    Check(!Diagnostics.Check(path, drawing).Any(), "valid marking export: " + kind);
                    var shapes = Geometry.Parse(drawing, path);
                    Check(shapes.Count == polygons.Count * (tfl ? 1 : 4), "every polygon exports filled or with four edges: " + kind);
                    Check(Geometry.Objects(Geometry.WrapObject(drawing)).Count == 1, "marking is one object");
                }
            }
            var threshold = RunwayMarkingOptions.Defaults(RunwayMarkingKind.Threshold);
            var zebra = RunwayMarkings.Polygons(anchor, 0, threshold);
            Check(zebra.Count == 12 && zebra.Count(p => p.All(v => v.Lon < anchor.Lon)) == 6 && zebra.Count(p => p.All(v => v.Lon > anchor.Lon)) == 6, "threshold stripes leave centre clear");
            var bars = RunwayMarkings.Polygons(anchor, 0, RunwayMarkingOptions.Defaults(RunwayMarkingKind.SideBars));
            Check(bars.Count == 6, "three bars on each side");
            for (int n = 1; n <= 36; n++) foreach (string suffix in new[] { "", "L", "C", "R" })
                Check(RunwayMarkings.Polygons(anchor, 0, RunwayMarkingOptions.Defaults(RunwayMarkingKind.Numbers) with { Number = n.ToString("D2") + suffix }).Count > 0, "number and suffix supported");
            void Reject(RunwayMarkingOptions options)
            {
                bool rejected = false; try { RunwayMarkings.Polygons(anchor, 0, options); } catch (FormatException) { rejected = true; }
                Check(rejected, "invalid marking rejected");
            }
            Reject(threshold with { Count = 11 }); Reject(threshold with { Width = 3 }); Reject(threshold with { Gap = -1 });
            Reject(threshold with { Length = double.NaN }); Reject(threshold with { Count = 201 });
            Reject(RunwayMarkingOptions.Defaults(RunwayMarkingKind.Numbers) with { Number = "37" });
            Reject(RunwayMarkingOptions.Defaults(RunwayMarkingKind.SideBars) with { Width = 5 });
        });
        Run("danger zone FIR filtering and labelled GEO", () =>
        {
            AirspaceArea Area(string name, params (double X, double Y)[] p) => new(name, [p.Select(v => new GeoPoint(v.X, v.Y)).ToList()]);
            var fir = Area("FIR", (0,0), (4,0), (4,4), (0,4));
            var inside = Area("URD001", (1,1), (2,1), (2,2), (1,2));
            var outside = Area("URD002", (5,5), (6,5), (6,6), (5,6));
            var crossing = Area("URD003", (3,1), (5,1), (5,2), (3,2));
            Check(DangerZoneImport.Matches(inside, fir, true) && !DangerZoneImport.Matches(outside, fir, false), "inside and outside selection");
            Check(!DangerZoneImport.Matches(crossing, fir, true) && DangerZoneImport.Matches(crossing, fir, false), "crossing filter");
            var concave = Area("concave", (0,0), (4,0), (4,4), (3,4), (3,1), (1,1), (1,4), (0,4));
            var bridge = Area("bridge", (.5,2), (3.5,2), (3.5,3), (.5,3));
            Check(!DangerZoneImport.Matches(bridge, concave, true), "edges leaving a concave FIR are excluded even when every vertex is inside");
            var hole = Area("hole", (0,0), (4,0), (4,4), (0,4)); hole.Rings.Add([new(1,1),new(2,1),new(2,2),new(1,2)]);
            Check(!DangerZoneImport.Contains(hole, new(1.5,1.5)), "GeoJSON hole respected");
            var dateline = Area("dateline", (179,0), (-179,0), (-179,4), (179,4));
            Check(DangerZoneImport.Contains(dateline, new(180,2)) && !DangerZoneImport.Contains(dateline, new(0,2)), "dateline boundary");
            string json = "{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"properties\":{\"designator\":\"URD001\"},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[[[1,1],[2,1],[2,2],[1,2],[1,1]]]}}]}";
            var zones = DangerZoneImport.Read(json, "zones.geojson");
            Check(zones.Single().Name == "URD001" && zones[0].Rings[0].Count == 4, "GeoJSON names and rings");
            string contour = Geometry.Serialize(inside.Rings[0], false, "DANGER", true);
            zones = DangerZoneImport.Read("//SPECIAL AREA URD001 GND - FL100 - START\n" + contour + "//SPECIAL AREA URD001 GND - FL100 - END\n", "zones.danger");
            Check(zones.Single().Name == "URD001 GND - FL100", "Aurora special-area names");
            var position = DangerZoneImport.LabelPosition(inside, fir);
            Check(DangerZoneImport.Contains(inside, position) && DangerZoneImport.Contains(fir, position), "label positioned inside zone and FIR");
            string drawing = DangerZoneImport.Drawing([inside, outside, crossing], fir, true, 100, "DANGER");
            Check(Geometry.Objects(drawing).Count == 1 && drawing.Contains("// Text geometry") && !drawing.Contains("URD002"), "only matching zone and vector label exported as one object");
            Check(Geometry.Parse(drawing, "zones.geo").Count > 4 && !Diagnostics.Check("zones.geo", drawing).Any(), "text is GEO geometry and output validates");
            string firText = "T;TEST;0;0;\nT;TEST;0;4;\nT;TEST;4;4;\nT;TEST;4;0;\nT;TEST;0;0;\n";
            Check(DangerZoneImport.Read(firText, "test.fir", fir: true).Single().Name == "TEST", "FIR named closed track");
            bool rejected = false; try { DangerZoneImport.Read("1;1;2;2;DANGER;\n", "bad.geo"); } catch (FormatException) { rejected = true; }
            Check(rejected, "open danger contour rejected");
            string installed = @"C:\Aurora\SectorFiles\Include\UHHH\FIR\danger.danger";
            if (File.Exists(installed)) Check(DangerZoneImport.Read(Document.ReadText(installed), installed).Count > 5, "installed danger file parses");
        });
        Run("openAIP type filtering download cache and refresh", () =>
        {
            string Feature(int type) => "{\"type\":\"Feature\",\"properties\":{\"type\":" + type + ",\"name\":\"ZONE" + type + "\"},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[[[1,1],[2,1],[2,2],[1,2],[1,1]]]}}";
            string json = "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(',', new[] {1,2,3,4}.Select(Feature)) + "]}";
            Check(OpenAipAirspaces.Parse(json).Select(zone => zone.Name).SequenceEqual(new[] { "ZONE1","ZONE2","ZONE3" }), "restricted, danger, and prohibited areas are included");
            string cache = Path.Combine(Path.GetTempPath(), "tmp-airspace-cache-" + Guid.NewGuid().ToString("N"));
            using var handler = new AirspaceTestHandler(json); using var client = new HttpClient(handler); using var service = new OpenAipAirspaces(client, cache);
            var first = Task.Run(() => service.LoadAsync("RU", false, CancellationToken.None)).GetAwaiter().GetResult();
            Check(first.Zones.Count == 3 && handler.Requests == 1 && File.Exists(Path.Combine(cache, "ru_asp.geojson")), "one download includes all three zone types");
            Check(Task.Run(() => service.LoadAsync("ru", false, CancellationToken.None)).GetAwaiter().GetResult().Zones.Count == 3 && handler.Requests == 1, "fresh cache includes all three zone types");
            Task.Run(() => service.LoadAsync("ru", true, CancellationToken.None)).GetAwaiter().GetResult(); Check(handler.Requests == 2, "explicit refresh downloads again");
            bool rejected = false; try { OpenAipAirspaces.Countries("../ru"); } catch (FormatException) { rejected = true; } Check(rejected, "country validation");
            string sample = Path.Combine(Path.GetTempPath(), "tmp-sector-ru-airspaces.geojson");
            string firPath = @"C:\Aurora\SectorFiles\Include\UWWW\UWWW\uwww.fir";
            if (File.Exists(sample) && File.Exists(firPath))
            {
                var zones = OpenAipAirspaces.Parse(File.ReadAllText(sample)); var fir = DangerZoneImport.Read(Document.ReadText(firPath), firPath, fir: true).First();
                var matched = zones.Where(z => DangerZoneImport.Matches(z, fir, true)).ToList();
                Check(matched.Count > 0, "live downloaded Russian export matches Samara FIR");
                Console.WriteLine($"openAIP / UWWW FIR: {matched.Count} zones inside out of {zones.Count}");
            }
        });
        Run("GEO TFL roundtrip", () =>
        {
            const string triangle = "55;37;55.1;37;BUILDING;\n55;37.1;55.1;37;BUILDING;\n55;37.1;55;37;BUILDING;\n";
            string tfl = Conversion.GeoToTfl(triangle); Check(Geometry.Parse(tfl, "a.tfl").Single().Vertices.Count == 3, "triangle"); string geo = Conversion.TflToGeo(tfl); Check(Geometry.Parse(geo, "a.geo").Count == 3, "edges"); Check(!Diagnostics.Check("a.geo", geo).Any(), "valid output"); Check(Geometry.Parse(Conversion.GeoToTfl(geo), "a.tfl").Single().Vertices.Count == 3, "roundtrip");
        });
        Run("AIRPORT is a standard polygon colour without DEFINE", () =>
        {
            const string text = "STATIC;<AIRPORT>;1;<AIRPORT>;\nN055.37.21.819;E049.14.40.903;\nN055.37.16.084;E049.14.33.924;\nN055.37.15.359;E049.14.33.604;\n";
            var project = new SectorProject(); project.RefreshSymbols();
            foreach (var context in new SectorProject?[] { null, project })
            {
                Check(Diagnostics.Check("airport.tfl", text, context).Count == 0, "standalone AIRPORT accepted");
                Check(Diagnostics.Check("airport.isc", "[FILLCOLOR]\n" + text, context).Count == 0, "inline AIRPORT accepted");
                Check(Diagnostics.Check("airport.tfl", text.Replace("AIRPORT", "UNKNOWN_TEST_COLOUR"), context).Any(p => p.Message.StartsWith("Unknown colour:")), "unknown colours still diagnosed");
            }
            Check(Formats.ResolveColor("<AIRPORT>", project.Colors).ToArgb() == Color.FromArgb(58, 99, 0).ToArgb(), "standard AIRPORT fill is green");
            Check(Formats.SchemeRoles[".apt"] == "AIRPORTLABEL" && Formats.SchemeRoles[".ap"] == "AIRPORTLABEL" &&
                Formats.ResolveColor("AIRPORTLABEL", project.Colors).ToArgb() == Color.FromArgb(181, 181, 181).ToArgb(), "airport point labels keep a separate light default");
            project.Scheme["AIRPORT"] = "#123456"; project.RefreshSymbols();
            Check(Formats.ResolveColor("<AIRPORT>", project.Colors).ToArgb() == Color.FromArgb(18, 52, 86).ToArgb(), "scheme can override AIRPORT");
        });
        Run("GEO documented HEX RGB and named colours accepted", () =>
        {
            foreach(string color in new[]{"#123456","#08466717","%24:183:108","APRON","$FF123456","0x123456"})
                Check(Diagnostics.Check("x.geo",$"55;37;55.1;37.1;{color};").Count==0,"valid GEO colour "+color);
            Check(Diagnostics.Check("x.geo","55;37;55.1;37.1;#GGGGGG;").Any(),"invalid HEX still diagnosed");
            string marking=RunwayMarkings.Drawing(new(37,55),0,RunwayMarkingOptions.Defaults(RunwayMarkingKind.Centerline),false,"#FFFFFF");
            Check(!Diagnostics.Check("markings.geo",marking).Any(),"GEO drawing tools accept HEX colours");
        });
        Run("TFL accepts two points and arbitrary ATC position headers", () =>
        {
            foreach (string position in new[] { "STATIC", "USTV_CTR", "USRO_TWR", "ANY_CUSTOM_POSITION", "USTV_CTR,USTV_APP" })
            {
                string text = $"{position};#FFFFFF;1;#FFFFFF;\nN057.10.35.229;E065.20.54.670;\nN057.10.35.943;E065.20.53.341;\n";
                Check(!Diagnostics.Check("two-points.tfl", text).Any(), "two-point header accepted: " + position);
                var shape = Geometry.Parse(text,"two-points.tfl").Single();
                Check(shape.Vertices.Count == 2 && shape.Polygon && shape.Outline == "#FFFFFF", "ATC TFL line retained: " + position);
                Check(!Diagnostics.Check("sector.isc", "[FILLCOLOR]\n" + text).Any(), "inline ISC TFL accepts header: " + position);
            }
            Check(Diagnostics.Check("one-point.tfl","STATIC;#FFFFFF;1;#FFFFFF;\n55;37;\n").Any(p => p.Message == "A polygon requires at least two vertices"), "one point remains invalid");
        });
        Run("FCL opens through FILLCOLOR with multiple ATC positions and native styles", () =>
        {
            string directory = Directory.CreateTempSubdirectory("tmp-sector-fcl-").FullName;
            string path = Path.Combine(directory,"LGAV_APP.fcl"), sector = Path.Combine(directory,"sector.isc");
            string source = """
                LGAV_APP LGAV_DEP;#00120000;1;#00120000;1;
                N038.09.56.002;E022.43.58.001;
                N038.09.56.002;E024.10.58.001;
                N038.12.56.002;E024.15.58.000;
                N037.33.56.002;E022.31.58.001;

                LGAV_TWR;ZONE_FILL;0;ZONE_BORDER;0;APRON;
                38;23;
                38;24;
                39;24;
                """;
            File.WriteAllText(path,source);
            File.WriteAllText(sector,"[DEFINE]\nZONE_FILL;#406080;\nZONE_BORDER;#7090A0;\n[FILLCOLOR]\nF;LGAV_APP.fcl\n");
            var project = new SectorProject();
            project.OpenSector(sector);
            Check(project.Missing.Count == 0 && project.Documents.ContainsKey(path),"ISC resolves the FCL reference");
            Check(!Diagnostics.Check(path,source,project).Any(),"callsign list, optional fields and bare defined colours are accepted");
            Check(Diagnostics.Check(path,source.Replace("ZONE_FILL","UNDEFINED"),project).Any(problem => problem.Message == "Unknown colour: UNDEFINED"),"undefined colours remain diagnostic errors");
            var document = project.Open(path);
            var polygons = project.Shapes(document);
            Check(polygons.Count == 2 && polygons.All(shape => shape.Polygon && shape.Role == ".fcl"),"both FCL polygons appear as layer geometry");
            Check(polygons[0].TranslucentFill && polygons[0].Vertices.Count == 4 && !polygons[1].TranslucentFill && polygons[1].Width == 0,"opacity and stroke width are retained");
            Check(Formats.ResolveColor(polygons[1].Fill,project.Colors).ToArgb() == Color.FromArgb(0x40,0x60,0x80).ToArgb(),"FCL resolves colours defined in ISC");
            Check(FormatHelp.Get(path,source,7,0)!.Fields[0].English == "Activation" && FormatHelp.Get(path,source,8,0)!.Fields[0].English == "Latitude","each header and vertex has the matching hint");
            var vertex = polygons[0].Vertices[0];
            string moved = Geometry.ReplaceVertices(document.Text,[(vertex,new GeoPoint(vertex.Point.Lon,vertex.Point.Lat + .01))]);
            Check(moved.StartsWith("LGAV_APP LGAV_DEP;#00120000;1;#00120000;1;") && moved.Contains("LGAV_TWR;ZONE_FILL;0;ZONE_BORDER;0;APRON;"),"moving a vertex keeps the activation and style rows");
            var localization = new Localization(new Preferences(Path.Combine(directory,"settings.json")));
            Check(SectorFileDialogs.Extensions.Contains(".fcl") && SectorFileDialogs.Caption(localization,".fcl").Contains("FCL"),"file creation lists FCL as its own type");
        });
        Run("stand numbers are map labels in GTS and ISC GATES", () =>
        {
            const string text = "38;USTR;N057.11.22.809;E065.19.50.000;\n35A;USTR;N057.11.18.781;E065.19.55.000;\n4U;USTR;N057.10.42.917;E065.21.00.000;\n";
            foreach (var (path,input) in new[] { ("stands.gts",text), ("sector.isc","[GATES]\n" + text) })
            {
                var shapes = Geometry.Parse(input,path);
                Check(shapes.Select(s => s.Label).SequenceEqual(new[] { "38", "35A", "4U" }),"stand identifiers retained as labels");
                Check(shapes.All(s => s.Vertices.Count == 1 && !s.Polygon),"stands remain individual points");
                Check(Geometry.Parse(input,path,mode:"points").Select(s => s.Label).SequenceEqual(new[] { "38", "35A", "4U" }),"point display mode retains labels");
            }
        });
        Run("taxiway labels are displayed for TXI and ISC TAXIWAY", () =>
        {
            const string text = "A;USTR;N057.11.22.809;E065.19.50.000;\nB2;USTR;N057.11.18.781;E065.19.55.000;\n";
            foreach (var (path,input) in new[] { ("taxiways.txi",text), ("sector.isc","[TAXIWAY]\n" + text) })
            {
                var shapes = Geometry.Parse(input,path);
                Check(shapes.Select(s => s.Label).SequenceEqual(new[] { "A", "B2" }),"taxiway identifiers retained as labels");
                Check(shapes.All(s => s.Vertices.Count == 1 && !s.Polygon),"taxiway labels retain coordinates");
                Check(Geometry.Parse(input,path,mode:"points").Select(s => s.Label).SequenceEqual(new[] { "A", "B2" }),"point display retains taxiway labels");
            }
        });
        Run("dashed lines retain physical dash and gap lengths in GEO and TFL", () =>
        {
            var a = new GeoPoint(37.5,55.5); var b = Figures.Rectangle(a,100,20)[1];
            var segments = Figures.DashSegments([a,b],10,5);
            Check(segments.Count == 7,"seven dashes over 100 meters");
            foreach(var segment in segments.Take(6)) Near(Coordinates.BearingDistance(segment[0],segment[1]).Distance,10,.001);
            for(int i=1;i<segments.Count;i++) Near(Coordinates.BearingDistance(segments[i-1][1],segments[i][0]).Distance,5,.001);
            foreach(bool tfl in new[] {false,true})
            {
                string value = Figures.DashedLine([a,b],10,5,tfl,"APRON"); string path = tfl ? "dashes.tfl" : "dashes.geo";
                Check(Geometry.Parse(value,path).Count == 7,"dash segments survive serialization");
                Check(!Diagnostics.Check(path,value).Any(),"valid dashed geometry");
            }
            bool rejected=false;try{Figures.DashSegments([a,b],0,5);}catch(FormatException){rejected=true;}Check(rejected,"zero dash rejected");
            var middle = Figures.Rectangle(a,12,20)[1];
            var bent = Figures.DashSegments([a,middle,new(middle.Lon,middle.Lat+.001)],10,5);
            Near(Coordinates.BearingDistance(middle,bent[1][0]).Distance,3,.01);
        });
        Run("launch points center text inside ring and apply magnetic variation", () =>
        {
            var center = new GeoPoint(37.5,55.5);
            foreach(string color in new[] {"APRON","DEFA"})
            {
                var value = Figures.LaunchPoint(center,"СТАРТ 12",20,color,0);
                var rotated = Figures.LaunchPoint(center,"СТАРТ 12",20,color,17);
                var ring=Geometry.Parse(value.CircleTfl,"launch.tfl").Single();
                var plain=Geometry.Parse(value.TextGeo,"launch.geo");var turned=Geometry.Parse(rotated.TextGeo,"launch.geo");
                Check(ring.Polygon && ring.Fill == "#5784BA" && ring.Outline == "#5784BA","circle is fixed-color filled TFL");
                Check(plain.All(s=>!s.Polygon&&s.Outline==color),"text uses GEO strokes and selected color");
                foreach(var v in ring.Vertices)Near(Coordinates.BearingDistance(center,v.Point).Distance,20,.06);
                var letters=plain.SelectMany(s=>s.Vertices).ToArray();
                Check(letters.All(v=>Coordinates.BearingDistance(center,v.Point).Distance<15.1),"text fits fully inside small ring");
                Near((letters.Min(v=>v.Point.Lon)+letters.Max(v=>v.Point.Lon))/2,center.Lon,.000001);
                Near((letters.Min(v=>v.Point.Lat)+letters.Max(v=>v.Point.Lat))/2,center.Lat,.000001);
                var expected=Coordinates.Rotate(letters[0].Point,center,17);var actual=turned.First().Vertices[0].Point;
                Check(Coordinates.BearingDistance(expected,actual).Distance<.1,"text uses magnetic rotation");
                var project = new SectorProject(); project.RefreshSymbols();
                var issues = Diagnostics.Check("launch.tfl",value.CircleTfl,project).Concat(Diagnostics.Check("launch.geo",value.TextGeo,project)).ToArray();
                Check(issues.Length == 0,"valid mixed-format launch geometry: " + string.Join(" | ", issues.Select(i=>i.Message)));
            }
        });
        Run("figures units radius rotation", () =>
        {
            var center = new GeoPoint(37.5, 55.5); var circle = Figures.Circle(center, 1852); Check(circle.Count == 72, "72 points"); foreach (var p in circle) Near(Coordinates.BearingDistance(center, p).Distance, 1852, .00001); var rect = Figures.Rectangle(center, 100, 200, 0); Near(Coordinates.BearingDistance(rect[0], rect[1]).Distance, 100, .01); var turned = Coordinates.Rotate(rect[1], center, 90); Check(turned.Lat < center.Lat, "clockwise"); Near(Figures.Units["ft"], .3048); Check(Figures.Circle(center, 100, 350, 10).Count == 5, "arc wrap");
        });
        Run("native text glyphs and multiline", () =>
        {
            string tfl = Figures.Text("ТЕСТ\nTest", new(37.5, 55.5), 20, true, "APRON"); var shapes = Geometry.Parse(tfl, "text.tfl"); Check(shapes.Count == 8, "one polygon per character"); Check(!Diagnostics.Check("text.tfl", tfl).Any(), "valid text"); string geo = Figures.Text("ТЕСТ 1234", new(37.5, 55.5), 20, false, "APRON"); Check(Geometry.Parse(geo, "text.geo").All(s => !s.Polygon && s.Vertices.Count == 2), "single strokes"); Check(!Diagnostics.Check("text.geo", geo).Any(), "valid GEO");
        });
        Run("legacy text strip compaction",()=>
        {
            var center=new GeoPoint(37.5,55.5);var value=new StringBuilder("// Text geometry\n");
            for(int i=0;i<30;i++)value.Append(Geometry.Serialize(Figures.Rectangle(new(center.Lon,center.Lat+i*.00001),60,.00001*Coordinates.Unit),true,"APRON"));
            var before=Geometry.Parse(value.ToString(),"legacy.tfl");Check(before.Count==30,"legacy strips");string compact=Figures.CompactText(before);var after=Geometry.Parse(compact,"legacy.tfl");Check(after.Count==1&&after[0].Vertices.Count<=6,"single contour");Check(Diagnostics.Check("legacy.tfl",compact).Count==0,"valid compact text");
        });
        Run("object annotation boundaries", () =>
        { string text = "55;37;55.1;37.1;APRON;\n" + Geometry.WrapObject(Geometry.Serialize(Figures.Rectangle(new(37.5, 55.5), 20, 30), true)); var range = Geometry.Objects(text).Single(); Check(range.Start > 0 && range.End == text.Length, "boundaries"); var shape = Geometry.Parse(text, "a.tfl").Last(); string changed = Geometry.ReplaceVertices(text, shape.Vertices.Select(v => (v, Coordinates.Rotate(v.Point, new(37.5, 55.5), 20)))); Check(changed.StartsWith("55;37;55.1;37.1;APRON;\n"), "unrelated text preserved"); });
        Run("format hints respect sections comments and reference fields", () =>
        {
            const string text = "[INFO]\n64.65\n72.48\n60\n25.64\n20\nUSTV;USTV/CS;\n[DEFINE]\nWHITE;%250:%250:%250; // note\n[GEO]\nF;map.geo\n// comment\n";
            Check(FormatHelp.Get("sector.isc", text, 8, 0) == null, "section header has no field hint");
            Check(FormatHelp.Get("sector.isc", text, 12, 0) == null, "comment has no hint even at first column");
            var info = FormatHelp.Get("sector.isc", text, 7, 8)!;
            Check(info.Fields[0].EnglishNote.Contains("directories"), "INFO directory hint stays in INFO");
            var reference = FormatHelp.Get("sector.isc", text, 11, 0)!;
            Check(reference.Format.Contains("F;"), "reference detected before semicolon");
            Check(FormatHelp.Get("sector.isc", text, 9, 27) == null, "inline comment has no data field hint");
        });
        Run("all format help entries", () =>
        { foreach (string ext in Formats.Modes.Keys) Check(FormatHelp.Get("sample" + ext, "", 1, 0) != null, "missing " + ext); Check(FormatHelp.Get("sector.isc", "[INFO]\n55\n37\n60\n34\n", 6, 0)!.Fields.Single().English == "MagneticVariation", "INFO index"); });
        Run("gate slot filters validation help and coordinate preservation",()=>
        {
            const string gate="A30;LGAV;N037.55.51.292;E023.56.40.780;M;";
            foreach(string filters in new[]{"","t_B73 t_A319 t_A32 c_OAL c_DNO c_HEQ c_GSU","w_","t_A320 t_B738 c_OAL c_AEE d_LGAV w_","  t_A320   c_0AL  w_  "})
            {
                string row=gate+filters+";\n";
                Check(Diagnostics.Check("airport.gts",row).Count==0,"valid optional slot filters "+filters);
                Check(Diagnostics.Check("sector.isc","[GATES]\n"+row).Count==0,"inline GATES slot filters");
                var shape=Geometry.Parse(row,"airport.gts").Single();
                string moved=Geometry.ReplaceVertices(row,shape.Vertices.Select(v=>(v,new GeoPoint(v.Point.Lon+.01,v.Point.Lat))));
                Check(moved.EndsWith(";M;"+filters+";\n"),"moving gate retains exact filters");
            }
            Check(Diagnostics.Check("airport.gts",gate.TrimEnd(';')+";\n").Count==0,"legacy five-field gates remain valid");
            foreach(string invalid in new[]{"x_A320","t_","c_","d_LGA","d_LGAVX","w_CARGO","t_A320,c_OAL"})
            {
                string row=gate+invalid+";\n"; var issue=Diagnostics.Check("airport.gts",row).Single();
                Check(row.Substring(issue.Column,issue.Length)==invalid,"highlight covers offending slot token "+invalid);
            }
            string bad=gate+"t_A320 c_ d_LGAV;\n";
            var problem=Diagnostics.Check("airport.gts",bad).Single(); Check(bad.Substring(problem.Column,problem.Length)=="c_","only invalid filter is highlighted");
            foreach(var (path,text,line) in new[]{("airport.gts",gate+"w_;",1),("sector.isc","[GATES]\n"+gate+"w_;",2)})
            {
                var hint=FormatHelp.Get(path,text,line,gate.Length+1)!;
                Check(hint.ActiveField==5&&hint.Fields[5].RussianNote.Contains("ИЛИ")&&hint.Fields[5].RussianNote.Contains("CARGO"),"slot help explains filter and cargo logic");
                Check(hint.Example.Contains("t_B73")&&hint.Example.Contains("w_;"),"templates contain filtered and cargo gate examples");
            }
        });
        Run("bulk vertex transform performance", () =>
        {
            var points = Enumerable.Range(0, 10000).Select(i => new GeoPoint(37.5 + i * .0000001, 55.5 + i * .0000001)); string text = Geometry.Serialize(points, true, "APRON"); var vertices = Geometry.Parse(text, "bulk.tfl").Single().Vertices;
            var watch = System.Diagnostics.Stopwatch.StartNew(); string value = Geometry.ReplaceVertices(text, vertices.Select(v => (v, Coordinates.Rotate(v.Point, new(37.5, 55.5), 20)))); watch.Stop(); Console.WriteLine($"10,000 vertex transform: {watch.ElapsedMilliseconds} ms"); Check(value != text && Coordinates.Pairs(value.Split('\n')[2]).Count == 1, "bulk transform");
        });
        string temp = Path.Combine(Path.GetTempPath(), "tmp-sector-csharp-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(temp);
        try
        {
            RunAiracTests(temp);
            RunEditorPerformanceRegressionTests(temp);
            RunEditorActionTests(temp);
            RunProcedureTests(temp);
            RunReferenceTests(temp);
            RunIdeChromeTests(temp);
            RunColorGutterTests(temp);
            RunCompletionTests(temp);
            RunSectionCompletionTests(temp);
            RunSectionDuplicateTests(temp);
            RunFileReferenceScopeTests(temp);
            RunRecoveryTests(temp);
            RunInteractiveDialogTests(temp);
            RunDialogEnterTests(temp);
            RunReverseCourseTests(temp);
            RunManualFigureTests(temp);
            RunVertexEditingTests(temp);
            RunDashedFigureTests(temp);
            RunObjectColorTests(temp);
            RunConverterMapTests(temp);
            RunCoordinateSystemTests(temp);
            RunRussianCoordinateTests(temp);
            RunObjectParameterTests(temp);
            RunTextSelectionTests(temp);
            RunCoordinateHighlightTests(temp);
            RunTreeSelectionTests(temp);
            RunRouteDisplayTests(temp);
            RunPointLabelTests(temp);
            RunModelessMapSettingsTests(temp);
            RunAutomaticFigureFormatTests(temp);
            RunAiracErrorTests(temp);
            RunRunwayThresholdTests(temp);
            RunCursorSelectionTests(temp);
            RunAirVertexTests(temp);
            RunAirEditingTests(temp);
            RunHoldingProcedureTests(temp);
            RunHoldingArrowTests(temp);
            RunSmoothProcedureTests(temp);
            RunSmoothFlyOverTests(temp);
            RunSmoothDirectTests(temp);
            RunSmoothPreviewTests(temp);
            RunSectorConnectionTests(temp);
            RunNewFileTypeTests(temp);
            Run("encoding CRLF backup conflict", () =>
            {
                string path = Path.Combine(temp, "sample.txt"); var cp = Encoding.GetEncoding(1251); File.WriteAllBytes(path, cp.GetBytes("// Русский\r\n55;37;\r\n")); var doc = Document.Read(path); Check(doc.Encoding.CodePage == 1251 && doc.Newline == "\r\n", "encoding"); doc.Text += "// changed\n"; doc.Save(); Check(File.ReadAllBytes(doc.LastBackupPath!).SequenceEqual(cp.GetBytes("// Русский\r\n55;37;\r\n")) && !File.Exists(path + ".bak"), "original backup in program folder"); doc.Text += "// again\n"; doc.Save(); File.AppendAllText(path, "external"); doc.Text += "// conflict\n"; bool conflict = false; try { doc.Save(); } catch (IOException) { conflict = true; }
                Check(conflict, "external change blocked");
            });
            Run("sector includes symbols declination", () =>
            {
                string sector = Path.Combine(temp, "sector.isc"), include = Path.Combine(temp, "Include"); Directory.CreateDirectory(include); File.WriteAllText(Path.Combine(include, "colors.def"), "CUSTOM;#123456;\n"); File.WriteAllText(Path.Combine(include, "point.fix"), "POINT;55.5;37.5;0;0;\n"); File.WriteAllText(sector, "[INFO]\n55\n37\n60\n34\n12.5\nInclude\n[DEFINE]\nF;colors.def\n[FIXES]\nF;point.fix\n"); var project = new SectorProject(); project.OpenSector(sector); Check(project.Documents.Count == 3, "includes"); Near(project.MagneticVariation, 12.5); Check(project.Colors["CUSTOM"] == "#123456" && project.References["POINT"] == new GeoPoint(37.5, 55.5), "symbols"); Check(project.Missing.Count == 0, "no missing");
            });
            Run("sector overview excludes optional map layers",()=>
            {
                string folder=Path.Combine(temp,"overview");Directory.CreateDirectory(folder);string sector=Path.Combine(folder,"sector.isc");
                File.WriteAllText(Path.Combine(folder,"area.tfl"),Geometry.Serialize(Figures.Rectangle(new(37.5,55.5),100,100),true,"APRON"));
                File.WriteAllText(Path.Combine(folder,"road.geo"),"55.5;37.5;55.6;37.6;APRON;\n");
                File.WriteAllText(sector,"[AIRPORT]\nTEST;0;0;55.5;37.5;Test;\n[RUNWAY]\nTEST;01;19;0;0;0;180;55.5;37.5;55.51;37.5;\n[FIXES]\nFIX;55.52;37.5;\n[GEO]\nF;road.geo\n55.5;37.5;55.6;37.6;APRON;\n[FILLCOLOR]\nF;area.tfl\n");
                var project=new SectorProject();var root=project.OpenSector(sector);Check(project.Documents.Count==3,"all references discovered");Check(project.Documents.Values.All(d=>!d.Visible&&!d.InLayerList),"no layers automatically added or visible");
                var isc = project.Open(sector); Check(isc == root && isc.Visible && isc.InLayerList, "ISC can be manually added as a map layer");
                var scene=project.Shapes(root);Check(scene.Count==2&&scene.All(s=>s.Role is ".apt" or ".rw"),"airports and runways only");
                var polygon=project.Open(Path.Combine(folder,"area.tfl"));Check(polygon.Visible&&project.Shapes(polygon).Single().Polygon,"manual polygon add works");
                var lines=project.Open(Path.Combine(folder,"road.geo"));Check(lines.Visible&&project.Shapes(lines).Count==1,"manual GEO add works");
                using var main = new MainWindow(Path.Combine(temp,"overview-settings.json"));
                File.WriteAllText(Path.Combine(folder,"other-sector.isc"), "[INFO]\n");
                string unrelated = Path.Combine(folder, "Include", "OTHER"); Directory.CreateDirectory(unrelated);
                File.WriteAllText(Path.Combine(unrelated, "other.geo"), "");
                string ownDirectory = Path.Combine(folder, "Include", "THIS"); Directory.CreateDirectory(ownDirectory);
                string ownFile = Path.Combine(ownDirectory, "local.tfl"); File.WriteAllText(ownFile, "");
                File.WriteAllText(sector, "[INFO]\nInclude/THIS\n" + File.ReadAllText(sector));
                main.OpenFile(sector, true);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var fileTree = (TreeView)typeof(MainWindow).GetField("tree", flags)!.GetValue(main)!;
                IEnumerable<string> TreeFiles(TreeNodeCollection nodes)
                { foreach (TreeNode node in nodes) { if (node.Tag is string p && File.Exists(p)) yield return p; foreach (string child in TreeFiles(node.Nodes)) yield return child; } }
                var treeFiles = TreeFiles(fileTree.Nodes).ToArray();
                Check(treeFiles.Length == 4 && treeFiles.Contains(sector) && treeFiles.Contains(ownFile), "tree contains sector references and explicit INFO directory files");
                Check(!treeFiles.Any(p => p.Contains("other", StringComparison.OrdinalIgnoreCase)), "unrelated sectors and directories excluded");
                var list = (ListView)typeof(MainWindow).GetField("layers", flags)!.GetValue(main)!;
                Check(list.Items.Count == 0, "sector starts with empty layer list");
                var iscLayer = main.Project.Open(sector);
                typeof(MainWindow).GetMethod("RefreshLayers", flags)!.Invoke(main, null);
                Check(list.Items.Count == 1 && list.Items[0].Checked && list.Items[0].Tag == iscLayer, "manually added ISC appears in map layers");
                iscLayer.Visible = false; iscLayer.InLayerList = false;
                main.OpenFile(Path.Combine(folder,"area.tfl"));
                Check(list.Items.Count == 1 && list.Items[0].Checked, "manual file added to list");
                main.Current.Visible = false;
                typeof(MainWindow).GetMethod("RefreshLayers", flags)!.Invoke(main, null);
                Check(list.Items.Count == 1 && !list.Items[0].Checked, "hidden manually added layer retained");
                main.Current.InLayerList = false;
                typeof(MainWindow).GetMethod("RefreshLayers", flags)!.Invoke(main, null);
                Check(list.Items.Count == 0, "removed layer disappears");
            });
            Run("installed USRO polygon regression",()=>
            {
                const string path=@"C:\Aurora\SectorFiles\Include\USTV\USRO\USRO.tfl";
                if(!File.Exists(path))return;var shapes=Geometry.Parse(Document.ReadText(path),path);Check(shapes.Any(s=>s.Polygon&&s.Vertices.Count>=3),"actual USRO polygons parsed");Console.WriteLine($"USRO: {shapes.Count(s=>s.Polygon)} polygons");
            });
            Run("UI native smoke comments save layout", () =>
            {
                string path = Path.Combine(temp, "map.geo"); File.WriteAllText(path, "55.5;37.5;55.51;37.51;APRON;\n"); using var main = new MainWindow(Path.Combine(temp, "settings.json")) { ShowInTaskbar = false, Opacity = 0 }; main.OpenFile(path); main.Show(); Application.DoEvents(); main.Map.Satellite = false;
                Check(!main.Map.ShowVertices, "vertices off"); main.Editor.Select(0, main.Editor.TextLength); main.ToggleComments(); Check(main.Current.Text.StartsWith("//"), "comment"); main.ToggleComments(); Check(main.Current.Text.StartsWith("55.5"), "uncomment"); Check(main.Save(), "save"); Check(File.ReadAllText(path) == main.Current.Text, "saved");
                var header=(FlowLayoutPanel)typeof(MainWindow).GetField("headerControls",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(main)!;
                var resizeFlags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var editorPane = (Panel)typeof(MainWindow).GetField("textPane", resizeFlags)!.GetValue(main)!;
                int previousWidth = editorPane.Width;
                typeof(MainWindow).GetMethod("ResizePane", resizeFlags)!.Invoke(main, [1, 100]);
                Check(editorPane.Width > previousWidth, "editor/map divider resizes panes");
                var toggles=((Dictionary<string,IconButton>)typeof(MainWindow).GetField("panelButtons",resizeFlags)!.GetValue(main)!).Values.ToArray();foreach(var toggle in toggles)toggle.PerformClick();Check(!main.Map.Visible&&!main.Editor.Visible,"independent panel hiding");foreach(var toggle in toggles.Reverse())toggle.PerformClick();Check(main.Map.Visible&&main.Editor.Visible,"panels restored");
                var auto=header.Controls.OfType<CheckBox>().Single();auto.Checked=false;var save=header.Controls.OfType<Button>().First(b=>b.Tag as string=="Save");Check(save.Visible,"manual Save visible");
                string disk=File.ReadAllText(path);main.Editor.AppendText("// manual mode\n");var wait=System.Diagnostics.Stopwatch.StartNew();while(wait.ElapsedMilliseconds<650){Application.DoEvents();Thread.Sleep(10);}Check(File.ReadAllText(path)==disk,"autosave disabled");save.PerformClick();Check(File.ReadAllText(path).Contains("manual mode"),"manual save");auto.Checked=true;
                main.L.Switch("ru"); Check(main.L.T("Save") == "Сохранить", "localization"); using var bitmap = new Bitmap(main.Width, main.Height); main.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(temp, "native-ui.png")); Console.WriteLine("UI screenshot: " + Path.Combine(temp, "native-ui.png")); main.Close();
            });
            Run("mixed launch point writes paired files and saves both in manual mode", () =>
            {
                string folder=Path.Combine(temp,"mixed-launch");Directory.CreateDirectory(folder);
                string labelFolder=Path.Combine(folder,"labels");Directory.CreateDirectory(labelFolder);
                string tflPath=Path.Combine(folder,"launch.tfl"),geoPath=Path.Combine(labelFolder,"independent-labels.geo");
                File.WriteAllText(tflPath,"// existing circle data");
                File.WriteAllText(geoPath,"// existing label data\n");
                using var main=new MainWindow(Path.Combine(temp,"mixed-launch-settings.json")) { ShowInTaskbar=false,Opacity=0 };
                main.Show();Application.DoEvents();
                var header=(FlowLayoutPanel)typeof(MainWindow).GetField("headerControls",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(main)!;header.Controls.OfType<CheckBox>().Single().Checked=false;
                var geometry=Figures.LaunchPoint(new(37.5,55.5),"12",10,"DEFA",17);
                using var choose=new System.Windows.Forms.Timer { Interval=50 };
                choose.Tick+=(_,_)=>
                {
                    var dialog=Application.OpenForms.OfType<DialogWindow>().LastOrDefault();if(dialog==null)return;
                    var choices=dialog.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(row=>row.Controls.OfType<ComboBox>()).ToArray();if(choices.Length!=2)return;
                    choices[0].Text=tflPath;choices[1].Text=geoPath;choose.Stop();
                    dialog.Content.Controls.OfType<FlowLayoutPanel>().SelectMany(row=>row.Controls.OfType<Button>()).Single(button=>button.Tag as string=="OK").PerformClick();
                };
                choose.Start();Check(Dialogs.DrawingOptions(main,main.L,main.Map,true),"launch dialog accepts independent destination files");
                Check(main.Map.LaunchTflPath==tflPath&&main.Map.LaunchGeoPath==geoPath,"destination choices retained for placement");
                main.AppendLaunchGeometry(geometry.CircleTfl,geometry.TextGeo,main.Map.LaunchTflPath,main.Map.LaunchGeoPath);
                var circle=main.Project.Documents[tflPath];var label=main.Project.Documents[geoPath];
                Check(circle.Visible&&label.Visible&&circle.InLayerList&&label.InLayerList,"both launch parts added to map layers");
                Check(circle.Dirty&&label.Dirty&&!File.ReadAllText(geoPath).Contains("Launch point label"),"manual mode retains unsaved pair");
                Check(Geometry.Objects(circle.Text).Single().Id==Geometry.Objects(label.Text).Single().Id,"paired parts share object identity");
                Check(main.Save(),"save paired geometry");
                Check(!circle.Dirty&&!label.Dirty&&File.ReadAllText(tflPath).Contains("#5784BA")&&File.ReadAllText(geoPath).StartsWith("// existing label data\n"),"manual Save writes both files preserving existing data");
                Check(Geometry.Parse(label.Text,geoPath).All(s=>!s.Polygon&&s.Outline=="DEFA"),"label file remains GEO with configured color");
                Check(File.ReadAllText(tflPath).StartsWith("// existing circle data\n")&&!File.Exists(Path.ChangeExtension(tflPath,".geo")),"appends after missing final newline without creating automatic GEO companion");
            });
            Run("editor paints HEX and RGB literals in their represented colors", () =>
            {
                string path = Path.Combine(temp,"literal-colors.def");
                string[] tokens = ["#FF0000", "%70:%210:%35", "%8:61:117", "#000000", "#fff", "0x123456", "$00112233"];
                string text = string.Join('\n',tokens.Select((token,i) => $"COLOR{i};{token};")) + "\n// COMMENT;#AABBCC;";
                File.WriteAllText(path,text);
                using var main = new MainWindow(Path.Combine(temp,"literal-colors-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); main.OpenFile(path); Application.DoEvents();
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                typeof(MainWindow).GetMethod("HighlightVisible",flags)!.Invoke(main,null);
                foreach (string token in tokens)
                {
                    main.Editor.Select(text.IndexOf(token,StringComparison.Ordinal),token.Length);
                    Check(main.Editor.SelectionColor.ToArgb() == ColorTranslator.FromHtml(Formats.ColorValue(token)!).ToArgb(),"literal rendered in its color: " + token);
                }
                main.Editor.Select(text.IndexOf("#000000",StringComparison.Ordinal),7);
                Check(main.Editor.SelectionBackColor.GetBrightness() > .5f,"black literal stays readable");
                main.Editor.Select(text.IndexOf("#AABBCC",StringComparison.Ordinal),7);
                Check(main.Editor.SelectionColor.ToArgb() == Theme.Comment.ToArgb(),"comments retain comment styling");
            });
            Run("editor hover explains highlighted errors", () =>
            {
                string path = Path.Combine(temp, "hover-errors.geo");
                const string text = "55;37;55.1;37.1;APRON";
                File.WriteAllText(path, text);
                using var main = new MainWindow(Path.Combine(temp, "hover-errors-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); main.OpenFile(path); Application.DoEvents();
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var hint = typeof(MainWindow).GetMethod("EditorHintText", flags)!;
                string actual = (string)hint.Invoke(main, [text.Length - 1])!;
                Check(actual == main.L.T("A data row must end with a semicolon"), "error explanation takes priority over field help");
                var issues = (Dictionary<string, List<Problem>>)typeof(MainWindow).GetField("problems", flags)!.GetValue(main)!;
                issues[path].Add(new(1, text.Length - 1, 1, "Second error"));
                actual = (string)hint.Invoke(main, [text.Length - 1])!;
                Check(actual.Contains("\nSecond error"), "overlapping errors both shown");
                Check(!( (string)hint.Invoke(main, [0])!).Contains("Second error"), "error limited to highlighted span");
                var mouse = typeof(MainWindow).GetMethod("EditorMouseMove", flags)!;
                mouse.Invoke(main, [main.Editor, new MouseEventArgs(MouseButtons.None, 0, 10, 10, 0)]);
                typeof(MainWindow).GetMethod("ClearEditorHint", flags)!.Invoke(main, null);
                Check((int)typeof(MainWindow).GetField("hintOffset", flags)!.GetValue(main)! == -1, "leaving or editing resets hover");
                string coordinatePath = Path.Combine(temp,"hover-coordinate.vor");
                const string coordinateText = "SUROV;N053.58.42.000;E048.00.36.000;";
                File.WriteAllText(coordinatePath,coordinateText); main.OpenFile(coordinatePath);
                int coordinateOffset = coordinateText.IndexOf("E048",StringComparison.Ordinal);
                string english = string.Join("\n",issues[coordinatePath].Select(p => p.Message));
                Check(english.Contains("Latitude: Latitude and longitude") && issues[coordinatePath].Count == 2,"reproduces screenshot diagnostics with a field prefix and parser error");
                main.L.Switch("ru");
                actual = (string)hint.Invoke(main,[coordinateOffset])!;
                Check(actual == "Широта: Широта и долгота перепутаны или выходят за диапазон\nОтсутствует обязательное поле: долгота","both overlapping coordinate errors are entirely Russian");
                main.L.Switch("en");
                Check((string)hint.Invoke(main,[coordinateOffset])! == english,"switching back restores original English diagnostics");
                Check(main.Editor.Text == coordinateText && !main.Current.Dirty,"translation does not modify the file or mark it dirty");
                string literalPath = Path.Combine(temp,"hover-literal.geo");
                const string literalText = "55;37;56;38;longitude;";
                File.WriteAllText(literalPath,literalText); main.OpenFile(literalPath); main.L.Switch("ru");
                actual = (string)hint.Invoke(main,[literalText.IndexOf("longitude",StringComparison.Ordinal)])!;
                Check(actual == "Неизвестный цвет: longitude","diagnostic translation preserves the exact user-defined colour identifier");
                var duplicate = Diagnostics.Check(Path.Combine(temp,"hover-sections.isc"),"[GEO]\n[GEO]\n").Single();
                Check(main.L.T(duplicate.Message) == "Повторная секция [GEO]; впервые объявлена в строке 1","dynamic section diagnostics translate their whole message and preserve the section name");
            });
            Run("editor hover describes ISC section headers and their file formats", () =>
            {
                string path = Path.Combine(temp,"hover-section-formats.isc");
                const string text = "[INFO]\n55\n37\n60\n40\n0\n[AIRPORTS]\n  [ airspace ] // note\n// [SID]\n[AIRSPACE]\n[PROFILE]\n";
                File.WriteAllText(path,text);
                var preferences = new Preferences(Path.Combine(temp,"hover-section-formats.json")) { Language = "ru" };
                preferences.Save();
                using var main = new MainWindow(preferences.Path) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); main.OpenFile(path); Application.DoEvents();
                var hint = typeof(MainWindow).GetMethod("EditorHintText",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                string Hover(string token) => (string)hint.Invoke(main,[text.IndexOf(token,StringComparison.Ordinal)])!;
                Check(Hover("[AIRPORTS]").Contains("Аэродромы") && Hover("[AIRPORTS]").Contains(".apt, .ap"),"airport alias explains the section and lists both extensions");
                Check(Hover("airspace").Contains("Границы воздушного пространства") && Hover("airspace").Contains(".fir"),"hover recognizes a spaced lowercase header and shows compatible FIR data");
                Check(Hover("[INFO]").Contains("Данные записываются прямо в файл .isc."),"INFO explains that its data goes in the sector file");
                Check(Hover("note") == "" && Hover("[SID]") == "","inline and standalone comments do not show section help");
                Check(Hover("[AIRSPACE]").StartsWith("Повторная секция [AIRSPACE]") && Hover("[AIRSPACE]").Contains("Форматы файлов"),"duplicate errors keep priority and include the section help");
                main.L.Switch("en");
                Check(Hover("[PROFILE]").Contains("Profile settings") && Hover("[PROFILE]").Contains(".cpr"),"file format and section description follow the interface language");
                Check(IscSections.All.Where(section => section.Name != "INFO").All(section => !string.IsNullOrEmpty(section.FileFormats)),"each documented section with linked data has a file format");
            });
            Run("editor completes project color names after angle bracket", () =>
            {
                string path = Path.Combine(temp,"completion.isc");
                File.WriteAllText(path,"[DEFINE]\nCUSTOM_COLOUR;#123456;\n[GEO]\n55;37;56;38;");
                using var main = new MainWindow(Path.Combine(temp,"completion-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); main.OpenFile(path); Application.DoEvents(); main.Editor.Focus(); main.Editor.Select(main.Editor.TextLength,0);
                main.Editor.SelectedText = "<"; Application.DoEvents();
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var popup = (ListBox)typeof(MainWindow).GetField("colorCompletion",flags)!.GetValue(main)!;
                Check(popup.Visible && popup.Items.Contains("<CUSTOM_COLOUR>"),"typing bracket shows project DEFINE colors");
                main.Editor.SelectedText = "cus"; Application.DoEvents();
                Check(popup.Visible && popup.Items.Count == 1,"typed prefix filters names case insensitively");
                typeof(MainWindow).GetMethod("ColorCompletionKey",flags)!.Invoke(main,[Keys.Tab]);
                Check(main.Current.Text.EndsWith("<CUSTOM_COLOUR>"),"Tab inserts complete color token");
                Check(!popup.Visible,"completion closes after acceptance");
                main.Editor.SelectedText = "; // <"; Application.DoEvents(); Check(!popup.Visible,"no completion in comments");
                main.Save();
            });
            Run("file tree colors formats and checks unopened syntax errors", () =>
            {
                string folder = Path.Combine(temp,"tree-diagnostics"); Directory.CreateDirectory(Path.Combine(folder,"nested"));
                string good = Path.Combine(folder,"good.geo"), bad = Path.Combine(folder,"nested","bad.plf");
                File.WriteAllText(good,"55;37;56;38;APRON;\n"); File.WriteAllText(bad,"STATIC;APRON;1;APRON;\n999;37;\n");
                using var main = new MainWindow(Path.Combine(temp,"tree-diagnostics-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); main.OpenFile(good); Application.DoEvents();
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var tree = (TreeView)typeof(MainWindow).GetField("tree",flags)!.GetValue(main)!;
                TreeNode Find(TreeNodeCollection nodes, string path)
                { foreach(TreeNode n in nodes) { if(n.Tag as string == path)return n; try{return Find(n.Nodes,path);}catch(KeyNotFoundException){} }throw new KeyNotFoundException(); }
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while(wait.ElapsedMilliseconds<5000 && Find(tree.Nodes,bad).ForeColor != Color.Salmon) { Application.DoEvents(); Thread.Sleep(10); }
                Check(Find(tree.Nodes,bad).ForeColor == Color.Salmon && Find(tree.Nodes,bad).Text.StartsWith("⚠"),"unopened errors are marked red before extension warnings");
                Check(Find(tree.Nodes,bad).Parent!.ForeColor == Color.Salmon,"collapsed error folder is marked");
                Check(Find(tree.Nodes,good).ForeColor != Theme.Text,"valid GEO has format color");
                Check(Find(tree.Nodes,bad).ToolTipText.Length > 0,"error details tooltip");
            });
            Run("context menu survives close until item dispatch finishes", () =>
            {
                using var owner = new Form { ShowInTaskbar = false, Opacity = 0 };
                owner.Show(); Application.DoEvents();
                for (int i = 0; i < 5; i++)
                {
                    using var menu = Theme.Menu(); bool clicked = false;
                    var colors = ((ToolStripProfessionalRenderer)menu.Renderer!).ColorTable;
                    Check(colors.MenuItemSelectedGradientBegin == Theme.Selected && colors.MenuItemSelectedGradientEnd == Theme.Selected && colors.CheckBackground == Theme.Selected, "menu selection and check use dark theme");
                    var item = new ToolStripMenuItem("Hide selected"); item.Click += (_, _) => clicked = true; menu.Items.Add(item);
                    Theme.ShowMenu(menu, owner, new Point(10, 10));
                    menu.Close(ToolStripDropDownCloseReason.ItemClicked);
                    Check(!menu.IsDisposed, "menu remains alive during close/click dispatch");
                    item.PerformClick(); Check(clicked, "command executes after close");
                    Application.DoEvents(); Check(menu.IsDisposed, "menu disposed after message dispatch");
                }
                using var pending = Theme.Menu(); Theme.ShowMenu(pending, owner, new Point(10, 10));
                owner.Dispose(); Check(pending.IsDisposed, "owner cleanup");
            });
            Run("last editor line remains fully visible at end of file", () =>
            {
                using var main = new MainWindow(Path.Combine(temp,"last-line-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); Application.DoEvents();
                main.Editor.Text = string.Concat(Enumerable.Repeat("// " + new string('x',250) + "\n", 3000)) + "LAST LINE";
                main.Editor.Select(main.Editor.TextLength,0); main.Editor.ScrollToCaret(); Application.DoEvents();
                Point last = main.Editor.GetPositionFromCharIndex(main.Editor.TextLength - 1);
                Console.WriteLine($"Last line y={last.Y}, font={main.Editor.Font.Height}, editor height={main.Editor.ClientSize.Height}");
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var status = (Label)typeof(MainWindow).GetField("status",flags)!.GetValue(main)!;
                int editorBottom = main.Editor.PointToScreen(new Point(0,main.Editor.ClientSize.Height)).Y;
                int statusTop = status.PointToScreen(Point.Empty).Y;
                Check(editorBottom <= statusTop, $"editor not covered by status bar: {editorBottom} <= {statusTop}");
                Check(last.Y + main.Editor.Font.Height <= main.Editor.ClientSize.Height, "last line fits native client area above scrollbar");
                main.Current.Text = "";
            });
            Run("dark scrollbars show clickable syntax error positions", () =>
            {
                string path = Path.Combine(temp,"scroll-errors.geo");
                File.WriteAllText(path,string.Join('\n',Enumerable.Range(1,3000).Select(i => i is 100 or 1500 or 2999 ? "55;37;56;38;#GG0000;" : "55;37;56;38;APRON;")));
                using var main = new MainWindow(Path.Combine(temp,"scroll-errors-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); main.OpenFile(path); Application.DoEvents();
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var markers = (ErrorScrollMarkers)typeof(MainWindow).GetField("errorMarkers",flags)!.GetValue(main)!;
                Check(markers.Visible && markers.Height > 100,"markers occupy scrollbar track");
                var grips = (Panel[])typeof(MainWindow).GetField("paneGrips",flags)!.GetValue(main)!;
                Check(markers.PointToScreen(new Point(markers.Width,0)).X <= grips[1].PointToScreen(Point.Empty).X,"error markers are not covered by pane divider");
                Check(markers.PositionForLine(100) < markers.PositionForLine(1500) && markers.PositionForLine(1500) < markers.PositionForLine(2999),"markers follow document line positions");
                using var bitmap = new Bitmap(markers.Width,markers.Height); markers.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                Check(bitmap.GetPixel(0,markers.PositionForLine(1500)).ToArgb() == Color.Salmon.ToArgb(),"syntax error marker rendered red");
                typeof(ErrorScrollMarkers).GetMethod("OnMouseDown",flags)!.Invoke(markers,[new MouseEventArgs(MouseButtons.Left,1,1,markers.PositionForLine(1500),0)]);
                Check(main.Editor.GetLineFromCharIndex(main.Editor.SelectionStart) == 1499,"marker click jumps to syntax error");
                using var screenshot = new Bitmap(main.Width,main.Height); main.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size)); screenshot.Save(Path.Combine(temp,"dark-scroll-errors.png"));
                Point markerPixel = main.PointToClient(markers.PointToScreen(new Point(1,markers.PositionForLine(1500))));
                Check(screenshot.GetPixel(markerPixel.X,markerPixel.Y).ToArgb() == Color.Salmon.ToArgb(),"marker is visible in complete window rendering");
            });
            Run("large document gutter paints without document-sized allocations", () =>
            {
                using var main = new MainWindow(Path.Combine(temp, "gutter-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
                main.Show(); Application.DoEvents();
                main.Editor.Text = string.Concat(Enumerable.Repeat("// line of sector data\n", 30000));
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var gutter = (Panel)typeof(MainWindow).GetField("gutter", flags)!.GetValue(main)!;
                var draw = typeof(MainWindow).GetMethod("DrawGutter", flags)!;
                using var bitmap = new Bitmap(400, main.Editor.Height);
                using var graphics = Graphics.FromImage(bitmap);
                using var args = new PaintEventArgs(graphics, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                draw.Invoke(main, [gutter, args]);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 20; i++) draw.Invoke(main, [gutter, args]);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Check(allocated < 2_000_000, $"gutter allocations bounded: {allocated}");
                Check(gutter.Width >= TextRenderer.MeasureText("30001", main.Editor.Font).Width, "gutter fits five digits at current DPI");
                bitmap.Save(Path.Combine(temp, "line-numbers.png"));
                main.Current.Text = "";
            });
            Run("Esri overzoom enlarges available parent instead of missing tile", () =>
            {
                foreach (bool blankHeader in new[] { false, true })
                {
                    using var owner = new Form { ShowInTaskbar = false, Opacity = 0 }; owner.Show(); Application.DoEvents();
                    using var source = new Bitmap(256,256); using(var paint = Graphics.FromImage(source))paint.Clear(Color.ForestGreen);
                    using var stream = new MemoryStream(); source.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                    using var handler = new TestTileHandler(stream.ToArray(),18,blankHeader); using var http = new HttpClient(handler);
                    using var layer = new TileLayer(owner,http) { Enabled = true, Provider = "Esri" };
                    using var bitmap = new Bitmap(600,400); using var graphics = Graphics.FromImage(bitmap);
                    layer.Draw(graphics,bitmap.Size,new GeoPoint(65.3,57.2),20);
                    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    var pending = (System.Collections.Concurrent.ConcurrentDictionary<string,byte>)typeof(TileLayer).GetField("pending",flags)!.GetValue(layer)!;
                    var wait = System.Diagnostics.Stopwatch.StartNew();
                    while(pending.Count > 0 && wait.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
                    graphics.Clear(Color.Black); layer.Draw(graphics,bitmap.Size,new GeoPoint(65.3,57.2),20);
                    Check(bitmap.GetPixel(300,200).ToArgb() == Color.ForestGreen.ToArgb(),"parent imagery enlarged after " + (blankHeader ? "blank header" : "404"));
                    Check(handler.Levels.Contains(18) && handler.Levels.Contains(20),"fallback finds available source level");
                    Check(handler.Requests.All(uri => uri.Query.Contains("blankTile=false")),"Esri placeholder disabled in requests");
                }
            });
            Run("satellite loads complete large viewport beyond queue and cache limits", () =>
            {
                using var owner = new Form { ShowInTaskbar = false, Opacity = 0 }; owner.Show(); Application.DoEvents();
                using var source = new Bitmap(256,256); using (var paint = Graphics.FromImage(source)) paint.Clear(Color.ForestGreen);
                using var stream = new MemoryStream(); source.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                using var handler = new TestTileHandler(stream.ToArray()); using var http = new HttpClient(handler);
                using var layer = new TileLayer(owner,http) { Enabled = true };
                using var bitmap = new Bitmap(4096,3072); using var graphics = Graphics.FromImage(bitmap);
                layer.Draw(graphics,bitmap.Size,new GeoPoint(65.3,57.2),16);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var pending = (System.Collections.Concurrent.ConcurrentDictionary<string,byte>)typeof(TileLayer).GetField("pending",flags)!.GetValue(layer)!;
                var wanted = (HashSet<string>)typeof(TileLayer).GetField("wanted",flags)!.GetValue(layer)!;
                var cache = (Dictionary<string,Bitmap>)typeof(TileLayer).GetField("cache",flags)!.GetValue(layer)!;
                Check(wanted.Count > 192,"viewport exceeds former cache limit");
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while(pending.Count > 0 && wait.ElapsedMilliseconds < 10000) { Application.DoEvents(); Thread.Sleep(5); }
                Check(wanted.All(cache.ContainsKey),$"all {wanted.Count} visible tiles loaded without moving map");
                Check(handler.MaxConcurrent <= 8,"network concurrency remains bounded");
                graphics.Clear(Color.Black); layer.Draw(graphics,bitmap.Size,new GeoPoint(65.3,57.2),16);
                Check(bitmap.GetPixel(10,10).ToArgb() == Color.ForestGreen.ToArgb() && bitmap.GetPixel(4000,3000).ToArgb() == Color.ForestGreen.ToArgb(),"whole viewport rendered without holes");
            });
            Run("Python-compatible snapping prefers vertices draft points and segments", () =>
            {
                string path=Path.Combine(temp,"snap.geo"); File.WriteAllText(path,"55.5;37.5;55.5;37.6;APRON;\n");
                var project=new SectorProject();var doc=project.Open(path);
                var l=new Localization(new Preferences(Path.Combine(temp,"snap-settings.json")));
                using var host=new Form { ShowInTaskbar=false,Opacity=0,Size=new(1100,800) };
                using var map=new MapCanvas(project,l) { Editing=true,Satellite=false,Current=doc };host.Controls.Add(map);host.Show();Application.DoEvents();map.Fit();
                var shape=project.Shapes(doc).Single();var a=shape.Vertices[0];var b=shape.Vertices[1];var sa=map.Screen(a.Point);var sb=map.Screen(b.Point);float dpi=map.DeviceDpi/96f;
                var middle=new PointF((sa.X+sb.X)/2,(sa.Y+sb.Y)/2);var near=new PointF(middle.X,middle.Y+8*dpi);
                Check(Math.Abs(map.Screen(map.Snap(near)).Y-middle.Y)<.01,"drawing snaps onto visible segment");
                var outside=new PointF(middle.X,middle.Y+11*dpi);Check(map.Snap(outside)==map.ToGeo(outside),"outside snap radius stays free");
                Check(map.Snap(new PointF(sa.X+5*dpi,sa.Y))==a.Point,"vertex has priority over line");
                Check(map.Snap(near,a,doc)==map.ToGeo(near),"moving vertex excludes its adjacent line");
                var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
                var draft=(List<GeoPoint>)typeof(MapCanvas).GetField("draft",flags)!.GetValue(map)!;var draftPoint=map.ToGeo(new PointF(middle.X,middle.Y+100*dpi));draft.Add(draftPoint);
                Check(map.Snap(new PointF(middle.X+5*dpi,middle.Y+100*dpi))==draftPoint,"drawing snaps to existing draft vertex");
                map.SetTool(MapTool.Point);GeoPoint? added=null;map.NamedPointRequested+=p=>added=p;
                void Mouse(string method,PointF p) => typeof(MapCanvas).GetMethod(method,flags)!.Invoke(map,[null,new MouseEventArgs(MouseButtons.Left,1,(int)p.X,(int)p.Y,0)]);
                Mouse("OnMouseDownMap",near);Mouse("OnMouseUpMap",near);Check(added.HasValue&&Math.Abs(map.Screen(added.Value).Y-middle.Y)<.01,"new point snaps to line");
                map.SetTool(MapTool.DashedLine);string drawn="";map.Drawn+=(value,_)=>drawn=value;
                Mouse("OnMouseDownMap",new PointF(sa.X+3*dpi,sa.Y));Mouse("OnMouseUpMap",new PointF(sa.X+3*dpi,sa.Y));Mouse("OnMouseDownMap",near);Mouse("OnMouseUpMap",near);map.FinishDrawing();
                Check(drawn.Length>0&&Geometry.Parse(drawn,"drawn.geo").First().Vertices[0].Point==a.Point,"dashed line uses exact snapped start");
                map.Cancel();doc.Visible=false;Check(map.Snap(near)==map.ToGeo(near),"hidden layers do not attract drawing");
            });
            Run("special use airspace dialog downloads all three categories and exports labelled GEO", () =>
            {
                var l = new Localization(new Preferences(Path.Combine(temp, "danger-settings.json")) { Language = "ru" });
                string firPath = Path.Combine(temp, "TEST.fir"); File.WriteAllText(firPath, "T;TEST FIR;0;0;\nT;TEST FIR;0;4;\nT;TEST FIR;4;4;\nT;TEST FIR;4;0;\nT;TEST FIR;0;0;\n");
                var project = new SectorProject(); project.Open(firPath);
                string Feature(int type, string name) =>
                    $$$"""{"type":"Feature","properties":{"type":{{{type}}},"name":"{{{name}}}"},"geometry":{"type":"Polygon","coordinates":[[[1,1],[2,1],[2,2],[1,2],[1,1]]]}}""";
                string json = "{\"type\":\"FeatureCollection\",\"features\":[" +
                    string.Join(',', new[] { Feature(1,"URR001"), Feature(2,"URD001"), Feature(3,"URP001"), Feature(4,"CTR001") }) + "]}";
                using var handler = new AirspaceTestHandler(json); using var client = new HttpClient(handler); using var service = new OpenAipAirspaces(client, Path.Combine(temp, "online-cache"));
                using var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new(900, 650) };
                using var map = new MapCanvas(project, l); host.Controls.Add(map); host.Show();
                using var timer = new System.Windows.Forms.Timer { Interval = 200 }; int stage = 0, ticks = 0;
                Exception? error = null; string? output = null; string? suffix = null;
                timer.Tick += (_, _) =>
                {
                    var dialog = Application.OpenForms.OfType<DialogWindow>().FirstOrDefault(w => w.Text == "Особые зоны");
                    try
                    {
                        Check(dialog != null, "special use airspace dialog opened");
                        IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
                        if (++ticks > 100) throw new Exception("Online preview timed out");
                        var preview = Descendants(dialog!).OfType<MapCanvas>().Single();
                        if (stage == 0)
                        {
                            Check(!Descendants(dialog!).OfType<CheckBox>().Any(), "all categories are always included");
                            stage = 1; Descendants(dialog!).OfType<Button>().Single(b => b.Text == l.T("Download / preview")).PerformClick(); return;
                        }
                        if (preview.Scene().Count() <= 4) return;
                        timer.Stop();
                        Check(handler.Requests == 1 && Descendants(dialog!).OfType<Label>().Any(c => c.Text.Contains("3 / 3")), "one request previews all three categories");
                        using var bitmap = new Bitmap(dialog!.Width, dialog.Height); dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(temp, "danger-zone-dialog.png"));
                        var import = Descendants(dialog).OfType<Button>().Single(b => b.Text == l.T("Import GEO"));
                        Check(dialog.Content.ClientRectangle.Contains(dialog.Content.PointToClient(import.PointToScreen(new Point(import.Width / 2, import.Height / 2)))), "import button visible without scrolling");
                        import.PerformClick();
                    }
                    catch (Exception ex) { error = ex; timer.Stop(); dialog?.Close(); }
                };
                timer.Start(); Dialogs.SpecialUseAirspace(host, l, map, (text, extension) => { output = text; suffix = extension; }, service);
                if (error != null) throw error;
                Check(output != null && suffix == ".geo" && output.Contains("// Text geometry") && output.Contains(OpenAipAirspaces.Attribution), "GEO contains vector labels and source attribution");
                Check(Geometry.Objects(output!).Count == 3 && !Diagnostics.Check("zones.geo", output!).Any(), "one valid GEO object for each of the three zones");
            });
            Run("runway marking dialog templates preview and export", () =>
            {
                var prefs = new Preferences(Path.Combine(temp, "marking-settings.json")) { Language = "ru" };
                var l = new Localization(prefs); var project = new SectorProject(); project.RefreshSymbols();
                using var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new(900, 650) };
                using var map = new MapCanvas(project, l) { Editing = true }; host.Controls.Add(map); host.Show();
                using var timer = new System.Windows.Forms.Timer { Interval = 400 };
                Exception? error = null; string? output = null; string? suffix = null;
                timer.Tick += (_, _) =>
                {
                    timer.Stop(); var dialog = Application.OpenForms.OfType<DialogWindow>().FirstOrDefault(w => w.Text == l.T("Runway and taxiway markings"));
                    try
                    {
                        Check(dialog != null, "marking dialog opened");
                        IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
                        var preview = Descendants(dialog!).OfType<MapCanvas>().Single();
                        var kinds = Descendants(dialog!).OfType<ComboBox>().Single(c => c.Items.Count == 9);
                        using var sheet = new Bitmap(900, 960); using var graphics = Graphics.FromImage(sheet); graphics.Clear(Color.FromArgb(23, 23, 23));
                        for (int i = 0; i < 9; i++)
                        {
                            kinds.SelectedIndex = i;
                            Check(preview.Scene().Any(), "template preview exists: " + i);
                            using var shot = new Bitmap(preview.Width, preview.Height); preview.DrawToBitmap(shot, new Rectangle(Point.Empty, shot.Size));
                            graphics.DrawImage(shot, new Rectangle(i % 3 * 300, i / 3 * 320 + 28, 300, 290));
                            graphics.DrawString(l.T(RunwayMarkings.Names[i]), SystemFonts.DefaultFont, Brushes.White, i % 3 * 300 + 6, i / 3 * 320 + 6);
                        }
                        sheet.Save(Path.Combine(temp, "runway-markings-preview.png"));
                        kinds.SelectedIndex = 5;
                        using var bitmap = new Bitmap(dialog!.Width, dialog.Height); dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(temp, "runway-marking-dialog.png"));
                        var draw = Descendants(dialog).OfType<Button>().Single(b => b.Text == l.T("Draw"));
                        Check(dialog.Content.ClientRectangle.Contains(dialog.Content.PointToClient(draw.PointToScreen(new Point(draw.Width / 2, draw.Height / 2)))), "draw button visible without scrolling");
                        draw.PerformClick();
                    }
                    catch (Exception ex) { error = ex; dialog?.Close(); }
                };
                timer.Start(); Dialogs.RunwayMarking(host, l, map, new GeoPoint(37.5, 55.5), (text, extension) => { output = text; suffix = extension; });
                if (error != null) throw error;
                Check(output != null && suffix == ".tfl" && Geometry.Parse(output, "marking.tfl").Count == 12 && !Diagnostics.Check("marking.tfl", output).Any(), "draw emits valid threshold TFL");
            });
            Run("holding dialog preview and draw", () =>
            {
                var l = new Localization(new Preferences(Path.Combine(temp, "holding-settings.json")));
                var project = new SectorProject(); project.RefreshSymbols();
                using var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new(900, 650) };
                using var map = new MapCanvas(project, l) { Editing = true }; host.Controls.Add(map); host.Show();
                using var timer = new System.Windows.Forms.Timer { Interval = 300 };
                Exception? error = null; string? output = null; string? suffix = null;
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    var dialog = Application.OpenForms.OfType<DialogWindow>().FirstOrDefault(w => w.Text == l.T("Draw holding pattern"));
                    try
                    {
                        Check(dialog != null, "holding dialog opened");
                        IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
                        var preview = Descendants(dialog!).OfType<MapCanvas>().Single();
                        Check(preview.Scene().Any() && preview.Width > 200 && dialog!.Content.Width > 200, "preview contains contour beside input fields");
                        using var bitmap = new Bitmap(dialog!.Width, dialog.Height); dialog.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(temp, "holding-dialog.png"));
                        Descendants(dialog).OfType<Button>().Single(b => b.Text == l.T("Draw")).PerformClick();
                    }
                    catch (Exception ex) { error = ex; dialog?.Close(); }
                };
                timer.Start(); Dialogs.Holding(host, l, map, new GeoPoint(37.5, 55.5), (text, extension) => { output = text; suffix = extension; });
                if (error != null) throw error;
                Check(output != null && suffix == ".geo" && !Diagnostics.Check("holding.geo", output).Any(), "draw emits valid geometry");
            });
            Run("freehand polygon drag release and cancellation", () =>
            {
                var l = new Localization(new Preferences(Path.Combine(temp, "freehand-settings.json")));
                using var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new(900, 650) };
                using var map = new MapCanvas(new SectorProject(), l) { Editing = true };
                host.Controls.Add(map); host.Show(); Application.DoEvents(); map.SetTool(MapTool.FreehandPolygon);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                void Mouse(string method, int x, int y, MouseButtons button = MouseButtons.Left) => typeof(MapCanvas).GetMethod(method, flags)!.Invoke(map, [null, new MouseEventArgs(button, 1, x, y, 0)]);
                var output = new List<(string Text, string Suffix)>(); map.Drawn += (text, suffix) => output.Add((text, suffix));
                Mouse("OnMouseDownMap", 100, 100); Mouse("OnMouseMoveMap", 200, 100); Mouse("OnMouseMoveMap", 200, 200); Mouse("OnMouseUpMap", 100, 200);
                Check(output.Count == 1 && output[0].Suffix == ".tfl", "release creates one TFL polygon");
                var shape = Geometry.Parse(output[0].Text, "freehand.tfl").Single();
                Check(shape.Polygon && shape.Vertices.Count == 4 && shape.Fill == "<APRON>", "contour and drawing colour retained");
                Check(!Diagnostics.Check("freehand.tfl", output[0].Text).Any() && !map.Capture, "valid polygon and mouse released");
                Mouse("OnMouseDownMap", 100, 100); Mouse("OnMouseUpMap", 100, 100);
                Check(output.Count == 1, "click creates no polygon");
                Mouse("OnMouseDownMap", 100, 100); Mouse("OnMouseMoveMap", 200, 100); map.Cancel(); Mouse("OnMouseUpMap", 200, 200);
                Check(output.Count == 1, "cancelled stroke stays cancelled on release");
                Mouse("OnMouseDownMap", 100, 100, MouseButtons.Right); Mouse("OnMouseMoveMap", 200, 100, MouseButtons.Right); Mouse("OnMouseUpMap", 200, 200, MouseButtons.Right);
                Check(output.Count == 1, "right drag only pans");
            });
            Run("right drag pans without drawing and imagery works in view mode", () =>
            {
                var l = new Localization(new Preferences(Path.Combine(temp,"pan-settings.json")));
                using var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new(900,650) };
                using var map = new MapCanvas(new SectorProject(), l) { Editing = false };
                Check(!map.Satellite && !map.UseSatellite, "satellite disabled by default");
                map.Satellite = true; Check(map.UseSatellite, "satellite can be enabled in view mode"); map.Satellite = false;
                host.Controls.Add(map); host.Show(); Application.DoEvents(); map.Editing = true; map.SetTool(MapTool.Text);
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                void Mouse(string method, MouseButtons button, int x, int y) => typeof(MapCanvas).GetMethod(method, flags)!.Invoke(map, [null, new MouseEventArgs(button, 1, x, y, 0)]);
                var before = map.Center;
                Mouse("OnMouseDownMap", MouseButtons.Right, 100,100); Mouse("OnMouseMoveMap", MouseButtons.Right, 150,130); Mouse("OnMouseUpMap", MouseButtons.Right, 150,130);
                Check(map.Center != before, "right drag moves map"); Check(map.Controls.Count == 0 && !map.Capture, "right drag creates no text and releases mouse");
                Mouse("OnMouseDownMap", MouseButtons.Right, 100,100); Mouse("OnMouseUpMap", MouseButtons.Right, 100,100);
                Check(map.Controls.Count == 0 && !map.Capture, "right click creates no object");
            });
            Run("native map insert transform object only", () =>
            {
                var prefs = new Preferences(Path.Combine(temp, "map-settings.json")); var l = new Localization(prefs); var project = new SectorProject(); string path = Path.Combine(temp, "object.tfl");
                File.WriteAllText(path, Geometry.Serialize(Figures.Rectangle(new(37.5, 55.5), 100, 160), true, "APRON") + Geometry.WrapObject(Figures.Text("ТЕСТ", new(37.51, 55.5), 20, true, "APRON")));
                var doc = project.Open(path); using var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new(1100, 800) }; using var map = new MapCanvas(project, l) { Editing = true, Satellite = false, Current = doc }; host.Controls.Add(map); host.Show(); Application.DoEvents(); map.Fit();
                map.Edited += (d, value) => { d.Text = value; d.GeometryText = null; }; Check(!map.SelectObject(doc, 5), "plain geometry cannot be selected as object"); var obj = Geometry.Objects(doc.Text).Single(); Check(map.SelectObject(doc, obj.Start + 1), "annotated object selectable"); string before = doc.Text; map.RotateSelected(30); Check(doc.Text != before, "numeric rotation changes geometry"); Check(doc.Text.StartsWith(before[..obj.Start]), "unrelated polygon unchanged"); int count = project.Shapes(doc).Sum(s => s.Vertices.Count); map.ScaleSelected(1.2); Check(project.Shapes(doc).Sum(s => s.Vertices.Count) == count, "scale retains topology");
                map.SetTool(MapTool.Insert); var shape = project.Shapes(doc)[0]; var a = map.Screen(shape.Vertices[0].Point); var b = map.Screen(shape.Vertices[1].Point); map.InsertVertex(new((a.X + b.X) / 2, (a.Y + b.Y) / 2)); Check(project.Shapes(doc)[0].Vertices.Count == 5, "insert vertex"); Check(!Diagnostics.Check(path, doc.Text, project).Any(), "edits produce valid TFL"); host.Close();
            });
            Run("native inline text starts after map click", () =>
            {
                var l = new Localization(new Preferences(Path.Combine(temp, "inline-settings.json"))); var project = new SectorProject(); using var host = new Form { ShowInTaskbar = false, Opacity = 0, Size = new(900, 650) }; using var map = new MapCanvas(project, l) { Editing = true, Satellite = false }; host.Controls.Add(map); host.Show(); Application.DoEvents(); map.SetTool(MapTool.Text); Check(map.Controls.Count == 0, "tool does not open text frame");
                var type = typeof(MapCanvas); type.GetMethod("OnMouseDownMap", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(map, [null, new MouseEventArgs(MouseButtons.Left, 1, 200, 180, 0)]); type.GetMethod("OnMouseUpMap", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(map, [null, new MouseEventArgs(MouseButtons.Left, 1, 200, 180, 0)]);
                Check(map.Controls.OfType<Panel>().Count() == 1, "inline panel created"); var text = map.Controls.OfType<Panel>().Single().Controls.OfType<RichTextBox>().Single(); text.Text = "ТЕСТ\nTest"; bool drawn = false; map.Drawn += (value, suffix) => { drawn = true; Check(value.Contains("Text geometry"), "text output"); }; map.FinishDrawing(); Check(drawn, "inline text committed"); map.Cancel(); Check(map.Controls.Count == 0, "cancel removes inline frame"); host.Close();
            });
        }
        finally { Console.WriteLine("Test artifacts: " + temp); }
        Console.WriteLine($"TOTAL {passed} passed, {failed} failed"); return failed == 0 ? 0 : 1;
    }
}

internal sealed class TestTileHandler(byte[] bytes, int maximumZoom = int.MaxValue, bool blankHeader = false) : HttpMessageHandler
{
    int concurrent, maximum;
    public System.Collections.Concurrent.ConcurrentBag<int> Levels { get; } = [];
    public System.Collections.Concurrent.ConcurrentBag<Uri> Requests { get; } = [];
    public int MaxConcurrent => maximum;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        int count = Interlocked.Increment(ref concurrent);
        int previous;
        do { previous = maximum; if (count <= previous) break; } while (Interlocked.CompareExchange(ref maximum,count,previous) != previous);
        try
        {
            await Task.Delay(5,cancellationToken); Requests.Add(request.RequestUri!);
            bool unavailable = false;
            if (request.RequestUri!.Segments.Length >= 3 && int.TryParse(request.RequestUri.Segments[^3].Trim('/'),out int level)) { Levels.Add(level); unavailable = level > maximumZoom; }
            if (unavailable && !blankHeader) return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            if (unavailable) response.Headers.Add("blank-tile","true");
            return response;
        }
        finally { Interlocked.Decrement(ref concurrent); }
    }
}
