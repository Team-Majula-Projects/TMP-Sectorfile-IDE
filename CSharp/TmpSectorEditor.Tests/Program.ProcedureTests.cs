using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunProcedureTests(string temp)
    {
        Run("SID STAR headers separate procedures even when airport reference exists", () =>
        {
            var references = new Dictionary<string,GeoPoint>(StringComparer.OrdinalIgnoreCase)
            { ["UWKE"] = new(52.0925,55.5647), ["FIXA"] = new(52.3,55.3), ["FIXB"] = new(52.4,55.4) };
            const string text = "UWKE;03;FIRST;55.9;52.6;\n55.1;52.1;FIRST POINT;\n55.2;52.2;SECOND POINT;\nUWKE;21;SECOND;55.8;52.7;5;\nFIXA;FIXA;\nFIXB;FIXB;\n55.5;52.5;<br>;\n55.6;52.6;\n";
            foreach (string extension in new[] { ".sid", ".str", ".isc" })
            {
                string source = extension == ".isc" ? "[STAR]\n" + text : text;
                var shapes = Geometry.Parse(source,"procedures" + extension,references);
                Check(shapes.Count == 3 && shapes.All(s => s.Vertices.Count == 2),"two headers and br delimit three independent paths: " + extension);
                Check(shapes.SelectMany(s => s.Vertices).All(v => v.Point.Lon is >= 52.1 and <= 52.6),"runway numbers never become longitude: " + extension);
                Check(shapes[0].Vertices[0].Point == new GeoPoint(52.1,55.1) && shapes[1].Vertices[0].Point == references["FIXA"],"tracks begin with their first actual waypoint");
                foreach (var vertex in shapes.SelectMany(s => s.Vertices))
                    Check(source.Substring(vertex.Offset,vertex.Length) == vertex.Literal && !vertex.Literal.Contains("UWKE"),"editable source spans refer to track coordinates only");
                foreach (string mode in new[] { "lines", "points", "polygon" })
                {
                    var rendered = Geometry.Parse(source,"procedures" + extension,references,mode);
                    Check(rendered.Sum(s => s.Vertices.Count) == 6 && rendered.All(s => s.Vertices.Count == (mode == "points" ? 1 : 2)),"explicit display modes preserve procedure boundaries and exclude header coordinates");
                }
            }
        });
        Run("procedure header diagnostics and help accept spaced runway designators", () =>
        {
            var project = new SectorProject(); project.References["UWKE"] = new(52.0925,55.5647); project.References["FIXA"] = new(52.3,55.3);
            const string header = "UWKE;17 L:17 R;PROC;FIXA;FIXA;0;;1;";
            string text = header + "\n55.1;52.1;\n55.2;52.2;\n";
            Check(Geometry.Parse(text,"test.sid",project.References).Single().Vertices.Count == 2,"header with multiple spaced runway numbers is not drawn");
            Check(Diagnostics.Check("test.sid",text,project).Count == 0,"header validates its label-coordinate fields instead of airport and runway");
            var help = FormatHelp.Get("test.sid",text,1,0)!;
            Check(help.Fields[0].English == "ICAO" && help.Format.StartsWith("ICAO;Runways;"),"procedure help identifies the whole header even at its first character");
            string invalid = header.Replace("FIXA;FIXA","E052.00.00.000;FIXA");
            var issue = Diagnostics.Check("test.str",invalid,project).Single();
            Check(issue.Message.StartsWith("Latitude: ") && issue.Column == invalid.IndexOf("E052",StringComparison.Ordinal),"invalid label latitude is highlighted in its own field");
        });
        string installed = @"C:\Aurora\SectorFiles\Include\UWWW\UWKE\UWKE.str";
        if (File.Exists(installed)) Run("UWKE procedures stay inside actual regional coordinate bounds", () =>
        {
            var project = new SectorProject(); var doc = project.Open(installed); project.References["UWKE"] = new(52.0925,55.5647);
            var shapes = project.Shapes(doc); var vertices = shapes.SelectMany(s => s.Vertices).ToArray();
            Console.WriteLine($"UWKE procedures: {shapes.Count} paths; {vertices.Length} vertices; longitude {vertices.Min(v => v.Point.Lon):F4}..{vertices.Max(v => v.Point.Lon):F4}; latitude {vertices.Min(v => v.Point.Lat):F4}..{vertices.Max(v => v.Point.Lat):F4}");
            Check(vertices.All(v => v.Point.Lon is > 49 and < 56 && v.Point.Lat is > 53 and < 58),"no spurious vertices near longitude 3 or 21 degrees");
            var rows = Geometry.Rows(doc.Text).ToDictionary(r => r.Number);
            Check(vertices.All(v => !rows[v.Line].Text.StartsWith("UWKE;",StringComparison.OrdinalIgnoreCase)),"no label header is used as a track vertex");
            Check(shapes.All(s => !Geometry.Rows(doc.Text).Any(r => r.Number > s.Vertices[0].Line && r.Number < s.Vertices[^1].Line && r.Text.StartsWith("UWKE;",StringComparison.OrdinalIgnoreCase))),"no track crosses another procedure header");
            using var host = new Form { ShowInTaskbar = false, Opacity = 0, ClientSize = new Size(850,700) };
            using var map = new MapCanvas(project,new Localization(new Preferences(Path.Combine(temp,"uwke-procedure-settings.json")))); host.Controls.Add(map); host.Show(); map.Fit(); Application.DoEvents();
            using var bitmap = new Bitmap(map.Width,map.Height); map.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
            string image = Path.Combine(temp,"uwke-procedures-map.png"); bitmap.Save(image); Console.WriteLine("UWKE map: " + image);
        });
    }
}
