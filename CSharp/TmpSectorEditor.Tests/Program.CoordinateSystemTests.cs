using System.Globalization;
using System.Text.Json;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunCoordinateSystemTests(string temp)
    {
        Run("coordinate systems match independent ProjNET reference for twenty datums and ellipsoidal heights", () =>
        {
            using var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"datum-reference.json")));
            int count = 0;
            foreach (var item in data.RootElement.GetProperty("fixtures").EnumerateArray())
            {
                string id = item.GetProperty("id").GetString()!; var input = item.GetProperty("input"); var expected = item.GetProperty("result");
                var actual = CoordinateSystems.ToWgs84(new(input[0].GetDouble(),input[1].GetDouble()),id,item.GetProperty("height").GetDouble());
                double error = Coordinates.BearingDistance(actual,new(expected[0].GetDouble(),expected[1].GetDouble())).Distance;
                Check(error < .015,$"{id} differs from independently generated reference by {error:F4} m"); count++;
            }
            Check(count == 40,"all twenty new static transformations tested at two heights");
        });
        Run("coordinate systems retain WGS84 and original PZ90.11 conversion compatibility", () =>
        {
            foreach (double height in new[] { 0d,1000d,-100d })
            {
                const string source = "55.5;37.5\nS033.51.00.000;E151.12.00.000;";
                Check(Conversion.ConvertCoordinates(source,"WGS84",height) == Conversion.ConvertCoordinates(source,false,height),"WGS84 formatting unchanged");
                Check(Conversion.ConvertCoordinates(source,"PZ90.11",height) == Conversion.ConvertCoordinates(source,true,height),"existing PZ90.11 transformation unchanged");
            }
            Check(Conversion.ConvertCoordinates("55.5;37.5","PZ90.02") == "N055.30.00.011;E037.30.00.016;\n","PZ90.02 is a distinct translation with known Aurora output");
        });
        Run("coordinate systems validate areas of use including dateline wrapping and invalid input", () =>
        {
            Check(CoordinateSystems.All.Count == 22 && CoordinateSystems.All.Select(system => system.Id).Distinct().Count() == 22,"unique source catalogue");
            Check(CoordinateSystems.Get("NZGD2000").Contains(new(-175,-40)),"New Zealand extent crosses the dateline");
            Check(CoordinateSystems.Get("SK42").Contains(new(37.5,55.5)) && CoordinateSystems.Get("SK42").Contains(new(-175,65)),"Russia extent wraps correctly");
            foreach (string id in new[] { "NAD27-CONUS","OSGB36","TOKYO","CH1903" })
            {
                bool rejected = false; try { CoordinateSystems.ToWgs84(new(37.5,55.5),id); } catch (FormatException error) { rejected = error.Message == CoordinateSystems.OutsideArea; }
                Check(rejected,"unrelated regional transformation rejected: " + id);
            }
            foreach (double invalid in new[] { double.NaN,double.PositiveInfinity,double.NegativeInfinity })
            { bool rejected = false; try { Conversion.ConvertCoordinates("55.5;37.5","PZ90.02",invalid); } catch (FormatException) { rejected = true; } Check(rejected,"nonfinite height rejected"); }
            bool unknown = false; try { Conversion.ConvertCoordinates("55.5;37.5","UNKNOWN"); } catch (FormatException) { unknown = true; } Check(unknown,"unknown datum cannot silently use WGS84");
        });
        Run("coordinate systems accept DMS WKT GeoJSON batch input and remain fast", () =>
        {
            string expected = Conversion.ConvertCoordinates("55.5;37.5","PZ90.02");
            foreach (string source in new[] { "N055.30.00.000;E037.30.00.000;","POINT (37.5 55.5)","{\"type\":\"Point\",\"coordinates\":[37.5,55.5]}" })
                Check(Conversion.ConvertCoordinates(source,"PZ90.02") == expected,"shared parser retained for " + source);
            string batch = string.Concat(Enumerable.Repeat("48.85;2.35\n",5000)); var watch = System.Diagnostics.Stopwatch.StartNew(); string result = Conversion.ConvertCoordinates(batch,"ED50"); watch.Stop();
            Check(result.Count(character => character == '\n') == 5000 && watch.ElapsedMilliseconds < 3000,"bulk transformation remains responsive");
            Console.WriteLine($"5,000 ED50 coordinates: {watch.Elapsed.TotalMilliseconds:F1} ms");
        });
        Run("coordinate systems native converter exposes international choices and previews transformed WGS84", () =>
        {
            foreach (string language in new[] { "en","ru" }) foreach (string id in new[] { "PZ90.02","OSGB36" })
            {
                var system = CoordinateSystems.Get(id); var sourcePoint = id == "OSGB36" ? new GeoPoint(1.717921580645,52.657570301933) : new GeoPoint(37.5,55.5);
                string source = string.Create(CultureInfo.InvariantCulture,$"{sourcePoint.Lat:R};{sourcePoint.Lon:R}");
                var l = new Localization(new Preferences(Path.Combine(temp,"datum-ui-" + language + id + ".json")) { Language = language });
                using var httpHandler = new ConverterTileHandler(); using var http = new HttpClient(httpHandler); using var owner = new Form { Opacity = 0, ShowInTaskbar = false }; owner.Show();
                Exception? error = null; bool completed = false; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_,_) =>
                {
                    var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                    try
                    {
                        var selector = (ComboBox)window.Controls.Find("converter-coordinate-system",true).Single();
                        Check(selector.Items.Count == 23 && selector.Items.Contains("NAD83") && selector.Items.Contains("GDA2020") && selector.Items.Contains("JGD2011"),"international datums visible");
                        selector.SelectedIndex = CoordinateSystems.All.ToList().FindIndex(value => value.Id == id) + 1;
                        ((Button)window.AcceptButton!).PerformClick(); var output = MapDescendants(window).OfType<RichTextBox>().Single(box => box.ReadOnly);
                        Check(output.Text == Conversion.ConvertCoordinates(source,id),"selected datum actually converts input");
                        var pane = MapDescendants(window).OfType<ConverterMapPane>().Single(); var expected = CoordinateSystems.ToWgs84(sourcePoint,id);
                        Check(Coordinates.BearingDistance(pane.Map.Center,expected).Distance < .03,"map centres on transformed WGS84 result");
                        var info = (Label)window.Controls.Find("converter-coordinate-system-info",true).Single();
                        Check(info.Text.Contains("EPSG:" + system.Epsg) && info.Text.Contains(l.T(system.Region)) && info.Text.Contains(l.T("Transformation accuracy:")),"area operation and accuracy shown");
                        Check(info.Height >= TextRenderer.MeasureText(info.Text,info.Font,new Size(info.Width - info.Padding.Horizontal,1000),TextFormatFlags.WordBreak).Height + info.Padding.Vertical,"datum help fits without clipping");
                        using var image = new Bitmap(window.Width,window.Height); window.DrawToBitmap(image,window.ClientRectangle); image.Save(Path.Combine(temp,"datum-ui-" + language + id + ".png")); completed = true; window.Close();
                    }
                    catch (Exception ex) { error = ex; window.Close(); }
                };
                timer.Start(); Dialogs.Converter(owner,l,new Document { Text = source },"Coordinates",_ => {},http); if (error != null) throw error; Check(completed,"native source selection completed");
            }
        });
        Run("coordinate systems wrong regional selection clears previous results and geometry", () =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"datum-invalid-area.json")) { Language = "ru" });
            using var handler = new ConverterTileHandler(); using var http = new HttpClient(handler); using var owner = new Form { Opacity = 0, ShowInTaskbar = false }; owner.Show();
            int stage = 0,ticks = 0; Exception? error = null; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (_,_) =>
            {
                var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                try
                {
                    if (++ticks > 150) throw new Exception("datum validation timed out");
                    var selector = (ComboBox)window.Controls.Find("converter-coordinate-system",true).Single(); var output = MapDescendants(window).OfType<RichTextBox>().Single(box => box.ReadOnly); var pane = MapDescendants(window).OfType<ConverterMapPane>().Single();
                    if (stage == 0)
                    {
                        stage = 1; selector.SelectedIndex = 1; ((Button)window.AcceptButton!).PerformClick(); Check(output.TextLength > 0,"initial WGS84 result");
                        selector.SelectedIndex = CoordinateSystems.All.ToList().FindIndex(system => system.Id == "NAD27-CONUS") + 1;
                    }
                    else if (stage == 1 && output.TextLength == 0 && pane.Map.Project.Documents.Count == 0)
                    {
                        Check(MapDescendants(window).OfType<Label>().Any(label => label.Text == l.T(CoordinateSystems.OutsideArea)),"regional error fully localized");
                        Check(!pane.Map.UseSatellite,"stale result removed from preview"); stage = 2; timer.Stop(); window.Close();
                    }
                }
                catch (Exception ex) { error = ex; timer.Stop(); window.Close(); }
            };
            timer.Start(); Dialogs.Converter(owner,l,new Document { Text = "55.5;37.5" },"Coordinates",_ => {},http); if (error != null) throw error; Check(stage == 2,"regional validation completed");
        });
    }
}
