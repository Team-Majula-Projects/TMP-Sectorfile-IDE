using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint = "SendMessageW")]
    static extern nint RouteListMessage(nint window,int message,nint w,nint l);
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint = "GetScrollPos")]
    static extern int RouteListScrollPosition(nint window,int bar);
    const string RouteFixture = "TEST;01;ALPHA1A;55.501;37.501;0;;1;\n55.5;37.5;\n55.502;37.502;\n55.503;37.503;<br>;\n55.504;37.504;\nTEST;19;BETA2B;55.506;37.503;1;FIX;1;\n55.505;37.5;\n55.507;37.503;\n";
    static void RunRouteDisplayTests(string temp)
    {
        Run("route manager keeps the scrolled viewport across visibility and catalogue refreshes",() =>
        {
            string path = Path.Combine(temp,"route-scroll.str"),settings = Path.Combine(temp,"route-scroll.json");
            string Procedure(string name) => $"TEST;01;{name};55.501;37.501;0;;1;\n55.5;37.5;\n55.502;37.502;\n";
            string original = string.Concat(Enumerable.Range(0,240).Select(i => Procedure("ROUTE" + i.ToString("D3"))));
            File.WriteAllText(path,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(MainWindow).GetMethod("ShowRoutes",flags)!.Invoke(main,[null]); Application.DoEvents();
            var window = Application.OpenForms.OfType<DialogWindow>().Single(form => form.Text == "Routes…");
            IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
            var controls = Children(window).ToArray(); var list = controls.OfType<ListView>().Single(control => control.Name == "route-list");
            void Pump()
            { var watch = System.Diagnostics.Stopwatch.StartNew(); while (watch.ElapsedMilliseconds < 1100) { Application.DoEvents(); Thread.Sleep(10); } }
            Check(list.Items.Count == 240,"large route catalogue is loaded");
            list.Columns[4].Width = 600;
            list.Items[0].Selected = true; list.Items[0].Focused = true;
            list.EnsureVisible(list.Items.Count - 1); Application.DoEvents();
            RouteListMessage(list.Handle,0x1014,120,0); // LVM_SCROLL, horizontal pixels
            int scrollX = RouteListScrollPosition(list.Handle,0); Check(scrollX > 0,"native horizontal scroll is active");
            string topName = list.TopItem!.Text; int topY = list.TopItem.Bounds.Top;
            Check(list.TopItem.Index > 200 && list.Items[^1].Bounds.Bottom <= list.ClientSize.Height,"native list is at the bottom with an earlier selected row outside the viewport");
            list.Items[^1].Checked = false; Pump();
            Check(list.TopItem?.Text == topName && list.TopItem.Bounds.Top == topY && RouteListScrollPosition(list.Handle,0) == scrollX,"checkbox refresh must not scroll back to the earlier selected row");
            main.Current.Visible = false; main.Map.RefreshScene(); Pump();
            Check(list.TopItem?.Text == topName && list.Items.Cast<ListViewItem>().All(item => !item.Checked),"external layer update changes checks without changing the viewport");
            main.Current.Visible = true; main.Current.GeometryText = null; main.Map.RefreshScene(); Pump();
            Check(list.TopItem?.Text == topName,"geometry cache refresh keeps the current scroll position");
            // A real catalogue change must retain the visible route by identity,
            // rather than using its now-outdated numeric index.
            main.Current.Text = Procedure("INSERTED") + original; main.Current.GeometryText = null; main.Project.RefreshSymbols(); main.Map.RefreshScene(); Pump();
            Check(list.Items.Count == 241 && list.TopItem?.Text == topName && list.TopItem.Bounds.Top == topY && RouteListScrollPosition(list.Handle,0) == scrollX,"inserting an earlier procedure preserves both scroll axes and the visible route anchor");
            Check(list.SelectedItems.Count == 1 && list.SelectedItems[0].Text == "ROUTE000","refresh keeps selection without forcing it into view");
            controls.OfType<TextBox>().Single(control => control.Name == "route-search").Text = "ROUTE23";
            Check(list.Items.Count == 10 && list.TopItem?.Index == 0,"explicit search starts its results at the top");
            window.Close();
        });
        Run("route display keeps procedure names labels branch identities and editable source spans",() =>
        {
            foreach (string ext in new[] { ".sid",".str",".isc" }) foreach (string mode in new[] { "auto","mixed","lines","polygon","points" })
            {
                string text = ext == ".isc" ? "[STAR]\n" + RouteFixture : RouteFixture;
                var shapes = Geometry.Parse(text,"test" + ext,mode:mode);
                var routes = shapes.Select(shape => shape.Route).OfType<MapRoute>().DistinctBy(route => route.Key).ToArray();
                Check(routes.Length == 2 && routes[0].Name == "ALPHA1A" && routes[1].Name == "BETA2B","two named procedures across every display mode");
                Check(routes[0].LabelPosition == new GeoPoint(37.501,55.501) && routes[1].Type == 1,"label positions and optional type are interpreted per Aurora specification");
                Check(routes[0].Airport == "TEST" && routes[0].Runways == "01","airport and runway preserved");
                Check(shapes.Count(shape => shape.Route?.Key == routes[0].Key) == (mode == "points" ? 4 : 2),"br segments share a single selectable procedure");
                Check(shapes.SelectMany(shape => shape.Vertices).All(vertex => text.Substring(vertex.Offset,vertex.Length) == vertex.Literal && !vertex.Literal.Contains("TEST")),"only path vertices are editable geometry");
            }
            var repeated = Geometry.Parse(RouteFixture + RouteFixture,"test.sid").Select(shape => shape.Route!).DistinctBy(route => route.Key).ToArray();
            Check(repeated.Length == 4,"repeated declarations remain independently selectable");
        });
        Run("route display VFR local and enroute groups follow IVAO identifiers with named fixes",() =>
        {
            var refs = new Dictionary<string,GeoPoint>(StringComparer.OrdinalIgnoreCase) { ["POLOT"] = new(37.5,55.5),["FIX WITH SPACE"] = new(37.6,55.6) };
            foreach (string ext in new[] { ".vrt",".isc" })
            {
                string text = "[VFRROUTE]\n1;POLOT;POLOT;\n1;FIX WITH SPACE;FIX WITH SPACE;\n2;55.6;37.6;\n2;55.7;37.7;\n1;55.8;37.8;\n1;55.9;37.9;\n[VFRRTEENR]\nNorthbound;1;POLOT;POLOT;\nNorthbound;1;FIX WITH SPACE;FIX WITH SPACE;\nNorthbound;2;55.8;37.8;\nNorthbound;2;55.9;37.9;\n";
                var shapes = Geometry.Parse(text,"test" + ext,refs);
                var routes = shapes.Select(shape => shape.Route!).DistinctBy(route => route.Key).ToArray();
                Check(routes.Length == 4 && shapes.Count == 5,"same route id rejoins in the list while distinct ENR groups remain separate");
                Check(routes[2].Name == "Northbound" && routes[2].Group == "1" && routes[3].Group == "2","group number is not part of the coordinate");
                Check(shapes[0].Vertices[1].Point == refs["FIX WITH SPACE"],"reference names retain catalogue coordinates");
            }
            var bare = Geometry.Parse("Route1;POLOT;POLOT;\nRoute1;FIX WITH SPACE;FIX WITH SPACE;\n","test.vrt",refs);
            Check(bare.Single().Route?.Name == "Route1","existing named VFR files without section headers still work");
            var airway = Geometry.Parse("L;A33;55;37;\nL;A33;56;38;\nT;A33;55;37;\nT;A33;56;38;\nT;B44;56;37;\nT;B44;57;38;\n","test.awl");
            Check(airway.Select(shape => shape.Route!.Key).Distinct().Count() == 2 && airway.Count(shape => shape.Label == "A33") == 2,"airway labels and tracks have the same route identity");
        });
        Run("route display colours names visibility and cache updates do not alter sector text",() =>
        {
            string path = Path.Combine(temp,"route-render.sid"); File.WriteAllText(path,RouteFixture);
            var project = new SectorProject(); var doc = project.Open(path);
            using var host = new Form { Opacity = 0,ShowInTaskbar = false,ClientSize = new(800,600) };
            using var map = new MapCanvas(project,new Localization(new Preferences(Path.Combine(temp,"route-render.json")))); host.Controls.Add(map); host.Show(); map.Fit();
            var routes = map.Routes(doc); Check(routes.Count == 2,"catalogue contains both routes");
            Color first = map.RouteColor(doc,routes[0].Key),second = map.RouteColor(doc,routes[1].Key); Check(first != second,"separate routes have separate colours");
            using (var bitmap = new Bitmap(map.Width,map.Height))
            {
                map.DrawToBitmap(bitmap,map.ClientRectangle); bitmap.Save(Path.Combine(temp,"route-render-all.png"));
                foreach (var route in routes)
                {
                    var p = map.Screen(route.LabelPosition!.Value); var color = map.RouteColor(doc,route.Key);
                    Check(Enumerable.Range(Math.Max(0,(int)p.X + 5),Math.Max(0,Math.Min(120,bitmap.Width - (int)p.X - 5))).Any(x => Enumerable.Range(Math.Max(0,(int)p.Y - 16),16).Where(y => y < bitmap.Height).Any(y => bitmap.GetPixel(x,y).ToArgb() == color.ToArgb())),"route name drawn at its specified label position");
                }
            }
            map.SetRouteVisibility(doc,[routes[0].Key],false); Check(map.Scene().Count() == 1 && map.Scene().All(entry => entry.Shape.Route?.Key == routes[1].Key),"hiding a procedure removes all of its br branches");
            doc.SetRoutesVisible([routes[1].Key],false); Check(!map.Scene().Any(),"scene cache tracks per-document visibility changes");
            map.SetRouteVisibility(doc,routes.Select(route => route.Key),true); Check(map.Scene().Count() == 3 && map.RouteColor(doc,routes[0].Key) == first,"show all restores paths and preserves colours");
            Check(!doc.Dirty && doc.Text == RouteFixture && File.ReadAllText(path) == RouteFixture,"display actions never rewrite source or mark it modified");
            doc.Text += "// edit\n"; var updated = map.Routes(doc); Check(updated.Select(route => route.Key).SequenceEqual(routes.Select(route => route.Key)),"unrelated edits preserve stable route identities");
        });
        Run("route display overview and none modes still offer a native route catalogue",() =>
        {
            string path = Path.Combine(temp,"route-overview.isc"); File.WriteAllText(path,"[SID]\n" + RouteFixture);
            var project = new SectorProject(); var doc = project.Open(path); doc.SectorOverviewOnly = true; doc.GeometryText = null;
            using var map = new MapCanvas(project,new Localization(new Preferences(Path.Combine(temp,"route-overview.json"))));
            Check(!map.Scene().Any() && map.Routes(doc).Count == 2,"sector overview keeps map unchanged but exposes inline procedures");
            doc.SectorOverviewOnly = false; doc.Mode = "none"; doc.GeometryText = null;
            Check(!map.Scene().Any() && map.Routes(doc).Count == 2,"disabled layer does not lose its route list");
        });
        Run("route manager individual toggles bulk file scope search and localized controls",() =>
        {
            foreach (string language in new[] { "en","ru" })
            {
                string folder = Path.Combine(temp,"route-manager-" + language); Directory.CreateDirectory(folder);
                string sid = Path.Combine(folder,"depart.sid"),vfr = Path.Combine(folder,"visual.vrt"),geo = Path.Combine(folder,"background.geo"),settings = Path.Combine(folder,"settings.json");
                File.WriteAllText(sid,RouteFixture); File.WriteAllText(vfr,"Route1;55.5;37.5;\nRoute1;55.6;37.6;\nRoute2;55.7;37.7;\nRoute2;55.8;37.8;\n"); File.WriteAllText(geo,"55;37;56;38;APRON;\n"); new Preferences(settings) { Autosave = false,Language = language }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(sid); var departure = main.Current; main.OpenFile(vfr); main.OpenFile(geo);
                var flags = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(MainWindow).GetMethod("ShowRoutes",flags)!.Invoke(main,[null]); Application.DoEvents();
                var window = Application.OpenForms.OfType<DialogWindow>().Single(form => form.Text == main.L.T("Routes…"));
                IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
                var controls = Children(window).ToArray(); var list = controls.OfType<ListView>().Single(control => control.Name == "route-list"); var files = controls.OfType<ComboBox>().Single(control => control.Name == "route-files"); var search = controls.OfType<TextBox>().Single(control => control.Name == "route-search");
                Check(list.Items.Count == 4 && list.Items.Cast<ListViewItem>().All(item => item.Checked),"modeless window lists procedures and VFR routes together");
                list.Items[0].Checked = false; Check(main.Map.Scene().Count(entry => entry.Shape.Route?.Name == "ALPHA1A") == 0,"individual checkbox hides all branches immediately");
                void Button(string key) => controls.OfType<Button>().Single(button => button.Text == main.L.T(key)).PerformClick();
                Button("Hide all"); Check(!main.Map.Scene().Any(entry => entry.Shape.Route != null) && main.Map.Scene().Count() == 1,"hide all retains non-route map layers");
                Button("Show all"); Check(main.Map.Scene().Count(entry => entry.Shape.Route != null) == 5,"show all restores both files");
                files.SelectedIndex = 1; Check(list.Items.Count == 2,"file scope displays its routes"); search.Text = "BETA"; Check(list.Items.Count == 1,"search filters route names");
                Button("Hide all"); Check(!main.Map.Scene().Any(entry => entry.Doc == departure) && main.Map.Scene().Count(entry => entry.Shape.Route != null) == 2,"bulk action affects selected file even with a search active");
                search.Clear(); Button("Show all");
                departure.Visible = false; main.Map.RefreshScene();
                // Refresh the catalogue after an external layer-visibility change.
                var watch = System.Diagnostics.Stopwatch.StartNew(); while (list.Items[0].Checked && watch.ElapsedMilliseconds < 2500) { Application.DoEvents(); Thread.Sleep(10); }
                Check(list.Items.Cast<ListViewItem>().All(item => !item.Checked),"disabled parent layer is reflected in route checkboxes");
                list.Items[0].Checked = true; Check(departure.Visible && main.Map.Scene().Count(entry => entry.Doc == departure) == 2,"enabling one route in a disabled layer only enables that procedure and its branches");
                Button("Show all");
                using (var bitmap = new Bitmap(window.Width,window.Height)) { window.DrawToBitmap(bitmap,window.ClientRectangle); bitmap.Save(Path.Combine(temp,"route-manager-" + language + ".png")); }
                Check(main.Project.Documents.Values.All(doc => !doc.Dirty),"visibility and filtering never create edits");
                window.Close();
            }
        });
        Run("route manager enables inline ISC procedures and layers in none mode",() =>
        {
            string path = Path.Combine(temp,"route-manager-inline.isc"),settings = Path.Combine(temp,"route-manager-inline.json"); File.WriteAllText(path,"[SID]\n" + RouteFixture); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); var doc = main.Current;
            doc.SectorOverviewOnly = true; doc.GeometryText = null; main.Map.RefreshScene(); Check(!main.Map.Scene().Any(),"overview starts with no procedure paths");
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(MainWindow).GetMethod("ShowRoutes",flags)!.Invoke(main,[doc]); Application.DoEvents();
            var window = Application.OpenForms.OfType<DialogWindow>().Single(form => form.Text == "Routes…");
            IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
            var list = Children(window).OfType<ListView>().Single(control => control.Name == "route-list"); Check(list.Items.Count == 2,"inline routes available without changing map mode");
            list.Items[1].Checked = true; Check(doc.Mode == "mixed" && main.Map.Scene().Single().Shape.Route?.Name == "BETA2B","single inline route activates mixed display and hides other procedures");
            doc.Mode = "none"; doc.GeometryText = null; main.Map.RefreshScene();
            Children(window).OfType<Button>().Single(button => button.Text == "Show all").PerformClick();
            Check(doc.Mode == "mixed" && main.Map.Scene().Count() == 3 && !doc.Dirty,"show all can restore a disabled ISC layer without source edits"); window.Close();
        });
        Run("route manager offers linked sector procedures before adding files to map or tabs",() =>
        {
            string folder = Path.Combine(temp,"route-sector-links"); Directory.CreateDirectory(folder);
            string path = Path.Combine(folder,"sector.isc"),sid = Path.Combine(folder,"TEST.sid"),settings = Path.Combine(folder,"settings.json");
            File.WriteAllText(path,"[SID]\nF;TEST.sid\n"); File.WriteAllText(sid,RouteFixture); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path,true);
            var doc = main.Project.Documents[sid]; Check(!doc.InLayerList && !doc.Visible && !main.Map.Scene().Any(),"sector procedures start disconnected from the map");
            var flags = BindingFlags.NonPublic | BindingFlags.Instance; typeof(MainWindow).GetMethod("ShowRoutes",flags)!.Invoke(main,[null]); Application.DoEvents();
            var window = Application.OpenForms.OfType<DialogWindow>().Single(form => form.Text == "Routes…");
            IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => Children(child).Prepend(child));
            var list = Children(window).OfType<ListView>().Single(control => control.Name == "route-list"); Check(list.Items.Count == 2 && list.Items.Cast<ListViewItem>().All(item => !item.Checked),"linked procedures are offered without opening another tab");
            list.Items[0].Checked = true; Check(doc.InLayerList && doc.Visible && main.Map.Scene().Count() == 2,"checking one procedure adds its source file as a layer with only its branches visible");
            Check(main.Current.Path == path && !doc.Dirty,"current editor tab and sector data are unchanged"); window.Close();
        });
    }
}
