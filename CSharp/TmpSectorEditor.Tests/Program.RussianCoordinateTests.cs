using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunRussianCoordinateTests(string temp)
    {
        var b4 = new GeoPoint(52 + 47d / 60 + 30d / 3600,54 + 38d / 60 + 18d / 3600);
        const string b4Text = "54 38 18с 052 47 30в";
        Run("Cyrillic AIP B4 reads full DMS before PZ90.11 transformation", () =>
        {
            var points = Conversion.ParseInput(b4Text);
            Console.WriteLine("B4 parsed: " + string.Join(" | ",points.Select(point => point.Pair)));
            Check(points.Count == 1,"one complete coordinate pair"); Near(points[0].Lat,b4.Lat); Near(points[0].Lon,b4.Lon);
            string expected = Conversion.ConvertCoordinates("54.63833333333333;52.79166666666667","PZ90.11");
            string actual = Conversion.ConvertCoordinates(b4Text,"PZ90.11"); Check(actual == expected,"Russian chart notation yields same conversion as exact decimal input");
            var converted = Conversion.ParseInput(actual).Single(); Check(Coordinates.BearingDistance(converted,b4).Distance < 1,"datum shift remains local rather than moving to another region");
            Console.WriteLine("B4 WGS84: " + actual.Trim());
        });
        Run("Cyrillic AIP chart table retains every degree minute second and hemisphere", () =>
        {
            string[] rows = [b4Text,"54 38 18с 052 47 27в","54 38 16с 052 47 27в","54 38 16с 052 47 27в","54 38 16с 052 47 31в"];
            var expected = new[] { b4,new GeoPoint(52 + 47d / 60 + 27d / 3600,b4.Lat),new(52 + 47d / 60 + 27d / 3600,54 + 38d / 60 + 16d / 3600),new(52 + 47d / 60 + 27d / 3600,54 + 38d / 60 + 16d / 3600),new(52 + 47d / 60 + 31d / 3600,54 + 38d / 60 + 16d / 3600) };
            var actual = Conversion.ParseInput(string.Join('\n',rows)); Check(actual.Count == 5,"five parking positions");
            for (int i = 0; i < actual.Count; i++) { Near(actual[i].Lat,expected[i].Lat); Near(actual[i].Lon,expected[i].Lon); }
        });
        Run("Cyrillic AIP directions support prefixes suffixes abbreviations and copied lookalikes", () =>
        {
            foreach (string text in new[] { b4Text,"54 38 18С 052 47 30В","54 38 18c 052 47 30b","54\u00a038\u00a018с\t052\u00a047\u00a030в","С54 38 18 В052 47 30","54°38′18″ с.ш. 052°47′30″ в.д.","с.ш. 54 38 18 в.д. 052 47 30","54 38 18с;052 47 30в;","широта: 54 38 18с; долгота: 052 47 30в" })
            { var point = Conversion.ParseInput(text).Single(); Near(point.Lat,b4.Lat); Near(point.Lon,b4.Lon); }
            var southwest = Conversion.ParseInput("54 38 18ю 052 47 30з").Single(); Near(southwest.Lat,-b4.Lat); Near(southwest.Lon,-b4.Lon);
            Near(Coordinates.Parse("54 38 18,5с").Value,54 + 38d / 60 + 18.5 / 3600);
            Check(Coordinates.Parse("54 38 18с").Axis == "lat" && Coordinates.Parse("052 47 30в").Axis == "lon","Russian hemispheres carry correct axes");
        });
        Run("Cyrillic AIP parsing keeps source spans and known point names intact", () =>
        {
            const string row = "Б4;UWKB;54 38 18с;052 47 30в; // стоянка";
            var vertex = Geometry.Field(row,7,250,2,null)!; Check(vertex != null,"native point fields accept Russian notation");
            Near(vertex!.Point.Lat,b4.Lat); Near(vertex.Point.Lon,b4.Lon);
            Check(row.Substring(vertex.Column,vertex.Length) == vertex.Literal && vertex.Offset == 250 + vertex.Column && vertex.Line == 7,"field source offsets unchanged");
            var pair = Coordinates.Pairs(row,7,250,extendedHemispheres:true).Single(); Check(row.Substring(pair.Column,pair.Length) == pair.Literal && pair.Offset == pair.Column + 250,"scanner source spans remain original Cyrillic text");
            var references = new Dictionary<string,GeoPoint> { ["СЕВЕР"] = b4, ["ВОСТОК"] = b4 };
            var lat = Coordinates.ResolveComponent("СЕВЕР",true,references); var lon = Coordinates.ResolveComponent("ВОСТОК",false,references);
            Near(lat.Value,b4.Lat); Near(lon.Value,b4.Lon);
            Check(Coordinates.IsReferenceToken("СЕВЕР") && !Coordinates.IsReferenceToken("С054.38.18.000"),"names and explicit Russian coordinates remain distinct");
            foreach (string name in new[] { "4B","4C","4В","4С" })
            {
                references[name] = b4; Near(Coordinates.ResolveComponent(name,true,references).Value,b4.Lat); Near(Coordinates.ResolveComponent(name,false,references).Value,b4.Lon);
            }
            var native = Coordinates.Pairs("4B;N054.38.18.000;E052.47.30.000;").Single(); Near(native.Point.Lat,b4.Lat); Near(native.Point.Lon,b4.Lon);
        });
        Run("Cyrillic AIP malformed rows cannot silently produce partial coordinates", () =>
        {
            foreach (string text in new[] { "54 38 18x 052 47 30y","54 38 18x;052 47 30y; // ; note","54 123 18с 052 47 30в","54 38 18с 052 47xx","С54 38 18Ю 052 47 30В","55.5 37.5 123","54 38 18с" })
            { bool rejected = false; try { Conversion.ParseInput(text); } catch (FormatException) { rejected = true; } Check(rejected,"incomplete input rejected: " + text); }
            foreach (string value in new[] { "N","С","Ю","В","З","С54 38 18Ю" })
            { bool rejected = false; try { Coordinates.Parse(value); } catch (FormatException) { rejected = true; } Check(rejected,"invalid component reports format error rather than crashing"); }
            Check(Conversion.ParseInput("POINT;55.5;37.5;1;0;").Single() == new GeoPoint(37.5,55.5),"existing structured sector fields retain metadata handling");
        });
        Run("Cyrillic AIP B4 converter preview and exported gate remain near UWKB", () =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"b4-converter.json")) { Language = "ru" });
            using var handler = new ConverterTileHandler(); using var http = new HttpClient(handler); using var owner = new Form { Opacity = 0, ShowInTaskbar = false }; owner.Show();
            Exception? error = null; bool completed = false; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (_,_) =>
            {
                var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                try
                {
                    var selector = (ComboBox)window.Controls.Find("converter-coordinate-system",true).Single(); selector.SelectedIndex = CoordinateSystems.All.ToList().FindIndex(system => system.Id == "PZ90.11") + 1;
                    ((Button)window.AcceptButton!).PerformClick(); var output = MapDescendants(window).OfType<RichTextBox>().Single(box => box.ReadOnly); var pane = MapDescendants(window).OfType<ConverterMapPane>().Single();
                    var point = Conversion.ParseInput(output.Text).Single(); Check(point.Lat is > 54.63 and < 54.65 && point.Lon is > 52.78 and < 52.80,"converted point stays in UWKB airport area");
                    Check(Coordinates.BearingDistance(point,pane.Map.Center).Distance < .03,"map marker matches output");
                    string gate = "TEST;UWKB;" + output.Text; var shape = Geometry.Parse(gate,"UWKB.gts").Single(); Check(shape.Vertices.Single().Point == point,"gate export retains corrected position");
                    Check(!Diagnostics.Check("UWKB.gts",gate).Any(),"corrected native GTS validates"); completed = true; window.Close();
                }
                catch (Exception ex) { error = ex; window.Close(); }
            };
            timer.Start(); Dialogs.Converter(owner,l,new Document { Text = b4Text },"Coordinates",_ => {},http); if (error != null) throw error; Check(completed,"native chart conversion completed");
        });
    }
}
