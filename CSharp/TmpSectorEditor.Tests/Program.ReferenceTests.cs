using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunReferenceTests(string temp)
    {
        Run("sector point catalogue resolves references without opening point tabs or map layers", () =>
        {
            string folder = Path.Combine(temp,"sector-point-catalogue"), active = Path.Combine(folder,"Include","ACTIVE"), other = Path.Combine(folder,"Include","OTHER");
            Directory.CreateDirectory(active); Directory.CreateDirectory(other);
            string sector = Path.Combine(folder,"Alpha.isc"), second = Path.Combine(folder,"Beta.isc"), points = Path.Combine(active,"towns.vfi"), route = Path.Combine(active,"route.vrt");
            File.WriteAllText(points,"Town One;;55.4;52.4;\nTown Two;;55.5;52.5;\nSHARED;;70;70;\n55;;70;70;\n");
            File.WriteAllText(Path.Combine(other,"neighbours.vfi"),"NEIGHBOUR;;60;60;\n");
            File.WriteAllText(route,"Route1;Town One;Town One;\nRoute1;Town Two;Town Two;\n");
            File.WriteAllText(sector,"[INFO]\n55\n52\n60\n40\n0\nACTIVE;ACTIVE\n[FIXES]\nSHARED;55;52;\n[VFRROUTE]\nF;route.vrt\n");
            File.WriteAllText(second,"[INFO]\n60\n60\n60\n40\n0\nOTHER\n");
            using var main = new MainWindow(Path.Combine(folder,"settings.json")) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(sector,true);
            var project = main.Project;
            var tabs = (Panel)typeof(MainWindow).GetField("editorTabs",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(main)!;
            Check(tabs.Controls.Count == 1 && project.Documents.ContainsKey(points),"point files are indexed while only the sector tab is open");
            Check(project.Documents.Values.All(d => !d.Visible && !d.InLayerList) && !main.Map.Scene().Any(),"catalogue indexing does not enable map layers");
            Check(project.References["Town One"] == new GeoPoint(52.4,55.4) && !project.References.ContainsKey("NEIGHBOUR"),"known points are scoped to declared sector directories");
            Check(project.References["SHARED"] == new GeoPoint(52,55),"explicit sector definitions take precedence over discovered duplicates");
            Check(Geometry.Parse("55;52;56;53;APRON;","numeric.geo",project.References)[0].Vertices[0].Point == new GeoPoint(52,55),"numeric point identifiers do not override literal coordinate values");
            var snapshot = project.CreateSnapshot(); snapshot.Documents[sector].Text += "// snapshot edit\n"; snapshot.RefreshSymbols();
            Check(snapshot.References["SHARED"] == new GeoPoint(52,55),"background snapshots preserve catalogue precedence");
            main.OpenFile(route);
            Check(tabs.Controls.Count == 2 && Diagnostics.Check(route,main.Current.Text,project).Count == 0 && project.Shapes(main.Current).Single().Vertices.Count == 2,"route opens with resolved points and no point-file tab");
            Check(!project.Documents[points].Visible && !project.Documents[points].InLayerList,"using references does not display their source file");
            main.OpenFile(second,true);
            Check(project.References.ContainsKey("NEIGHBOUR") && !project.References.ContainsKey("Town One") && !project.Documents.ContainsKey(points),"switching sectors replaces the reference catalogue");
        });
        Run("sector point catalogue includes files next to referenced airport data", () =>
        {
            string folder = Path.Combine(temp,"adjacent-point-catalogue"), airport = Path.Combine(folder,"Include","Airport"), unrelated = Path.Combine(airport,"Unrelated");
            Directory.CreateDirectory(unrelated);
            string sector = Path.Combine(folder,"Airport.isc"), points = Path.Combine(airport,"towns.vfi");
            File.WriteAllText(Path.Combine(airport,"route.vrt"),"Route1;Town;Town;\n"); File.WriteAllText(points,"Town;;55;52;\n");
            File.WriteAllText(Path.Combine(unrelated,"other.vfi"),"OTHER;;60;60;\n");
            File.WriteAllText(sector,"[VFRROUTE]\nF;Include/Airport/route.vrt\n");
            var project = new SectorProject(); project.OpenSector(sector);
            Check(project.References["Town"] == new GeoPoint(52,55) && !project.References.ContainsKey("OTHER"),"adjacent point sources are indexed without recursing into undeclared folders");
            Check(!project.Documents[points].Visible && !project.Documents[points].InLayerList,"adjacent catalogue sources stay hidden");
        });
        SectorProject Catalogue(string name)
        {
            string file = Path.Combine(temp,name + ".vfi");
            File.WriteAllText(file,"Tlyachne-Tamak;;55.4775;52.6255;\nStaraya Matveevka;;55.5447;53.2794;\nN55;;56;54;\nСтарый город;;55.8;52.8;\n");
            var project = new SectorProject(); project.Open(file); return project;
        }
        Run("known point references accept spaces case and mixed literal coordinate fields", () =>
        {
            var project = Catalogue("known-reference-fields");
            var town = project.References["Staraya Matveevka"];
            foreach (var sample in new[]
            {
                ("named.geo","Tlyachne-Tamak;Tlyachne-Tamak;staraya matveevka;STARAYA MATVEEVKA;APRON;\n",2),
                ("named.tfl","STATIC;<APRON>;1;<APRON>;\nTlyachne-Tamak;Tlyachne-Tamak;\nStaraya Matveevka;Staraya Matveevka;\nN55;N55;\n",3),
                ("mixed.fix","ALIAS;Staraya Matveevka;52.5;\n",1),
                ("mixed.geo","N055.00.00.000;Staraya Matveevka;Старый город;E052.00.00.000;APRON;\n",2)
            })
            {
                var vertices = Geometry.Parse(sample.Item2,sample.Item1,project.References).SelectMany(s => s.Vertices).ToArray();
                Check(vertices.Length == sample.Item3,"named coordinates render in " + sample.Item1);
                Check(Diagnostics.Check(sample.Item1,sample.Item2,project).Count == 0,"known identifiers are accepted by diagnostics in " + sample.Item1);
                Check(vertices.All(v => sample.Item2.Substring(v.Offset,v.Length) == v.Literal),"source spans retain exact identifiers and text");
            }
            var point = Geometry.Parse("ALIAS;Staraya Matveevka;52.5;","mixed.fix",project.References).Single().Vertices.Single().Point;
            Check(point == new GeoPoint(52.5,town.Lat),"only latitude is taken from the reference when longitude is literal");
            point = Geometry.Parse("ALIAS;N55;N55;","prefix.fix",project.References).Single().Vertices.Single().Point;
            Check(point == project.References["N55"],"known identifier takes precedence over coordinate-like spelling");
            string text = "Staraya Matveevka;Staraya Matveevka;56;54;APRON;\n";
            var doc = new Document { Text = text }; doc.Relocate(Path.Combine(temp,"reference-dependent.geo")); project.Documents[doc.Path!] = doc;
            var before = project.Shapes(doc); project.Documents.Values.Single(d => Formats.Ext(d.Path) == ".vfi").Text = "Staraya Matveevka;;55.9;53.9;\n"; project.RefreshSymbols();
            Check(!ReferenceEquals(before,project.Shapes(doc)) && project.Shapes(doc)[0].Vertices[0].Point == new GeoPoint(53.9,55.9) && doc.Text == text,"changing a known point updates dependent geometry without rewriting references");
        });
        Run("VFR point references distinguish named groups from enroute prefixes", () =>
        {
            var project = Catalogue("known-reference-routes");
            const string ordinary = "Route1;Tlyachne-Tamak;Tlyachne-Tamak;\nRoute1;Staraya Matveevka;Staraya Matveevka;\nRoute2;55;52;\nRoute2;Tlyachne-Tamak;53;\n";
            foreach (string source in new[] { ordinary,"[VFRROUTE]\n" + ordinary })
            {
                var routes = Geometry.Parse(source,"named.vrt",project.References);
                Check(routes.Count == 2 && routes.All(s => s.Vertices.Count == 2),"named group keeps coordinates in columns two and three");
                Check(routes[0].Vertices[0].Point == project.References["Tlyachne-Tamak"] && routes[1].Vertices[0].Point == new GeoPoint(52,55),"both referenced and integer coordinates retain their axes");
                Check(Diagnostics.Check("named.vrt",source,project).Count == 0,"route diagnostics use the same coordinate layout");
                Check(FormatHelp.Get("named.vrt",source,source.StartsWith('[') ? 2 : 1,7)!.Format.StartsWith("Group;"),"route field help follows the named-group layout");
            }
            const string enroute = "Northbound;1;Tlyachne-Tamak;Tlyachne-Tamak;\nNorthbound;1;Staraya Matveevka;Staraya Matveevka;\nNorthbound;2;N55;N55;\nNorthbound;2;Старый город;Старый город;\n";
            foreach (string source in new[] { enroute,"[VFRRTEENR]\n" + enroute })
                Check(Geometry.Parse(source,"enroute.vrt",project.References).Count == 2 && Diagnostics.Check("enroute.vrt",source,project).Count == 0,"route-name/group enroute format stays supported");
            Check(Geometry.Parse("[VFRROUTE]\n" + ordinary,"inline.isc",project.References).Count == 2,"inline VFR route section resolves the same reference catalogue");
        });
        Run("unknown point references stay errors and do not connect broken routes", () =>
        {
            var project = Catalogue("unknown-reference-routes");
            const string text = "Route1;Tlyachne-Tamak;Tlyachne-Tamak;\nRoute1;Missing town;Missing town;\nRoute1;Staraya Matveevka;Staraya Matveevka;\n";
            var issues = Diagnostics.Check("unknown.vrt",text,project);
            Check(issues.Count == 2 && issues.All(p => p.Line == 2 && p.Message == "Reference point not found: Missing town"),"unknown spaced identifier is reported precisely in each coordinate field");
            var routes = Geometry.Parse(text,"unknown.vrt",project.References);
            Check(routes.Count == 2 && routes.All(s => s.Vertices.Count == 1),"unresolved point breaks the route instead of generating a false segment");
            issues = Diagnostics.Check("invalid.vrt","Route1;N 055.60.00.000;E052.00.00.000;\n",project);
            Check(issues.Single().Message.Contains("Minutes and seconds"),"invalid DMS remains a coordinate error rather than a missing reference");
        });
        string pointsPath = @"C:\Aurora\SectorFiles\Include\UWWW\UWKE\UWKE.vfi", routesPath = Path.ChangeExtension(pointsPath,".vrt");
        string installedSector = @"C:\Aurora\SectorFiles\(UWWW) Samara FIR.isc";
        if (File.Exists(installedSector) && File.Exists(routesPath)) Run("Samara sector point catalogue resolves UWKE routes before any point file opens", () =>
        {
            var project = new SectorProject(); var watch = System.Diagnostics.Stopwatch.StartNew(); project.OpenSector(installedSector); watch.Stop();
            Check(project.References.ContainsKey("Tlyachne-Tamak") && project.References.ContainsKey("Staraya Matveevka"),"opening the sector discovers the airport VFI catalogue");
            var routes = project.Documents.TryGetValue(routesPath,out var loaded) ? loaded : Document.Read(routesPath);
            Check(Geometry.Parse(routes.Text,routesPath,project.References).Count == 4 && Diagnostics.Check(routesPath,routes.Text,project).Count == 0,"all four UWKE routes resolve using sector data alone");
            Check(project.Documents.Values.All(d => !d.Visible && !d.InLayerList),"point indexing leaves the initial sector map empty");
            Console.WriteLine($"Samara catalogue: {project.References.Count} known points; {project.Documents.Count} data files; sector load {watch.Elapsed.TotalMilliseconds:F1} ms");
        });
        if (File.Exists(pointsPath) && File.Exists(routesPath)) Run("UWKE VFR point references render all four named routes without false errors", () =>
        {
            var project = new SectorProject(); var points = project.Open(pointsPath); points.Visible = false; var routes = project.Open(routesPath);
            var shapes = project.Shapes(routes); var issues = Diagnostics.Check(routesPath,routes.Text,project);
            Console.WriteLine($"UWKE VFR: {project.References.Count} known points; {shapes.Count} routes; {shapes.Sum(s => s.Vertices.Count)} vertices; {issues.Count} errors");
            Check(shapes.Count == 4 && shapes.Select(s => s.Vertices.Count).SequenceEqual(new[] { 4,8,7,5 }) && issues.Count == 0,"real VFR file resolves every named point from its VFI file");
            foreach (var vertex in shapes.SelectMany(s => s.Vertices))
            {
                var row = Geometry.Rows(routes.Text).Single(r => r.Number == vertex.Line); string name = row.Text.Split(';')[1];
                Check(vertex.Point == project.References[name] && routes.Text.Substring(vertex.Offset,vertex.Length) == vertex.Literal,"rendered coordinates and original reference text match");
            }
            using var host = new Form { ShowInTaskbar = false, Opacity = 0, ClientSize = new Size(850,700) };
            using var map = new MapCanvas(project,new Localization(new Preferences(Path.Combine(temp,"uwke-vfr-settings.json")))); host.Controls.Add(map); host.Show(); map.Fit(); Application.DoEvents();
            using var bitmap = new Bitmap(map.Width,map.Height); map.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size)); string image = Path.Combine(temp,"uwke-vfr-reference-map.png"); bitmap.Save(image); Console.WriteLine("UWKE VFR map: " + image);
        });
    }
}
