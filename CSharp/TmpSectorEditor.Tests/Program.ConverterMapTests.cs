using System.Globalization;
using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static IEnumerable<Control> MapDescendants(Control parent) => parent.Controls.Cast<Control>().SelectMany(control => MapDescendants(control).Prepend(control));
    static void MapPumpUntil(Func<bool> ready,string message,int milliseconds = 6000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!ready() && watch.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(5); }
        Check(ready(),message);
    }
    static void RunConverterMapTests(string temp)
    {
        Run("converter map Little Navmap requests exact Mercator bounds independent of locale", () =>
        {
            var previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
                var uri = TileLayer.LittleNavmapImageUri("http://localhost:9123/custom/api/map/image",7,80,40);
                var query = uri.Query.TrimStart('?').Split('&').Select(field => field.Split('=',2)).ToDictionary(field => field[0],field => field[1]);
                Check(uri.AbsolutePath == "/custom/api/map/image" && uri.Port == 9123,"configured host port and prefix retained");
                var top = Coordinates.Geographic(80 * 256d,40 * 256d,7); var bottom = Coordinates.Geographic(81 * 256d,41 * 256d,7);
                Near(double.Parse(query["leftlon"],CultureInfo.InvariantCulture),top.Lon); Near(double.Parse(query["toplat"],CultureInfo.InvariantCulture),top.Lat);
                Near(double.Parse(query["rightlon"],CultureInfo.InvariantCulture),bottom.Lon); Near(double.Parse(query["bottomlat"],CultureInfo.InvariantCulture),bottom.Lat);
                Check(query["width"] == "256" && query["height"] == "256" && query["format"] == "png" && query["detailfactor"] == "10","documented WebAPI image parameters");
                foreach (string invalid in new[] { "file:///tmp/map","not a url","ftp://localhost/","http://user:password@localhost:8965/" })
                { bool rejected = false; try { TileLayer.NormalizeLittleNavmapAddress(invalid); } catch (FormatException) { rejected = true; } Check(rejected,"invalid connection rejected"); }
            }
            finally { CultureInfo.CurrentCulture = previous; }
        });
        Run("converter map Little Navmap tiles render asynchronously and isolate connection caches", () =>
        {
            using var owner = new Form { Opacity = 0, ShowInTaskbar = false }; owner.Show();
            using var handler = new ConverterTileHandler(); using var http = new HttpClient(handler); using var tiles = new TileLayer(owner,http) { Provider = TileLayer.LittleNavmapProvider, Enabled = true, LittleNavmapAddress = "http://navmap-a:8965/" };
            using var bitmap = new Bitmap(530,390); using var graphics = Graphics.FromImage(bitmap); var center = new GeoPoint(37.5,55.5);
            void Draw() { graphics.Clear(Color.Black); tiles.Draw(graphics,bitmap.Size,center,16); }
            Draw(); MapPumpUntil(() => tiles.HasVisibleTiles,"Little Navmap tiles arrive");
            var pending = (System.Collections.Concurrent.ConcurrentDictionary<string,byte>)typeof(TileLayer).GetField("pending",BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tiles)!;
            MapPumpUntil(() => pending.Count == 0,"viewport finishes"); Draw(); Check(bitmap.GetPixel(260,190).ToArgb() == Color.SteelBlue.ToArgb(),"map image rendered behind geometry");
            Check(handler.Requests.All(uri => uri.AbsolutePath == "/api/map/image" && uri.Host == "navmap-a"),"tiles use Little Navmap WebAPI");
            tiles.LittleNavmapAddress = "http://navmap-b:9123/"; Draw(); MapPumpUntil(() => pending.Count == 0,"new server finishes"); Draw();
            Check(bitmap.GetPixel(260,190).ToArgb() == Color.MediumPurple.ToArgb() && handler.Requests.Any(uri => uri.Host == "navmap-b" && uri.Port == 9123),"new endpoint cannot reuse old server tiles");
            var attributions = (Dictionary<string,string>)typeof(TileLayer).GetField("littleAttributions",BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(tiles)!;
            Check(attributions.Values.All(value => value.Contains("Fixture map") && !value.Contains("<a")),"source attribution retained without HTML markup");
        });
        Run("converter map refresh rejects stale tiles and closing cancels pending requests", () =>
        {
            using var owner = new Form { Opacity = 0, ShowInTaskbar = false }; owner.Show();
            using var handler = new ConverterTileHandler { HoldFirst = true }; using var http = new HttpClient(handler); using var tiles = new TileLayer(owner,http) { Enabled = true };
            using var bitmap = new Bitmap(64,64); using var graphics = Graphics.FromImage(bitmap); var center = Coordinates.Geographic(1152,1152,3);
            tiles.Draw(graphics,bitmap.Size,center,3); MapPumpUntil(() => handler.FirstStarted.Task.IsCompleted,"first fetch starts"); tiles.Reload(); tiles.Draw(graphics,bitmap.Size,center,3);
            MapPumpUntil(() => tiles.HasVisibleTiles,"refreshed image arrives before old request"); handler.Release.TrySetResult(); Application.DoEvents();
            var pending = (System.Collections.Concurrent.ConcurrentDictionary<string,byte>)typeof(TileLayer).GetField("pending",BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tiles)!;
            MapPumpUntil(() => pending.Count == 0,"old request settles"); tiles.Draw(graphics,bitmap.Size,center,3);
            Check(bitmap.GetPixel(20,20).ToArgb() == Color.ForestGreen.ToArgb(),"old red response cannot replace refreshed imagery");
            using var closingHandler = new ConverterTileHandler { HoldFirst = true }; using var closingHttp = new HttpClient(closingHandler); var closing = new TileLayer(owner,closingHttp) { Enabled = true };
            closing.Draw(graphics,bitmap.Size,center,3); MapPumpUntil(() => closingHandler.FirstStarted.Task.IsCompleted,"pending request starts before close"); closing.Dispose();
            MapPumpUntil(() => closingHandler.Cancelled > 0,"pending HTTP request cancelled on close");
        });
        Run("converter map background switches preserve position geometry and persist settings", () =>
        {
            string settings = Path.Combine(temp,"converter-map-pane.json"); var l = new Localization(new Preferences(settings) { Language = "ru" });
            var project = new SectorProject(); var doc = new Document { Text = "55.5;37.5;\n" }; doc.Relocate(Path.Combine(temp,"converter-map-pane.txt")); project.Documents[doc.Path!] = doc;
            using var handler = new ConverterTileHandler(); using var http = new HttpClient(handler); using var owner = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(440,620) };
            using var pane = new ConverterMapPane(project,l,http); owner.Controls.Add(pane); owner.Show(); Application.DoEvents();
            Check(handler.Requests.IsEmpty && !pane.Map.Satellite,"empty preview does not request an unrelated location");
            pane.SetHasResult(true); pane.Map.FocusPoint(new(37.5,55.5));
            using var bitmap = new Bitmap(owner.Width,owner.Height); owner.DrawToBitmap(bitmap,owner.ClientRectangle); MapPumpUntil(() => pane.Map.Tiles.HasVisibleTiles,"satellite preview loaded");
            var center = pane.Map.Center; int zoom = pane.Map.Zoom; string source = doc.Text;
            var background = (ComboBox)pane.Controls.Find("converter-background",true).Single(); var provider = (ComboBox)pane.Controls.Find("converter-satellite-provider",true).Single();
            background.SelectedIndex = 1; owner.DrawToBitmap(bitmap,owner.ClientRectangle); MapPumpUntil(() => pane.Map.Tiles.HasVisibleTiles,"Little Navmap preview loaded");
            Check(pane.Map.Tiles.Provider == TileLayer.LittleNavmapProvider && !provider.Visible && pane.Controls.Find("converter-map-connection",true).Single().Visible,"controls match selected background");
            Check(pane.Map.Center == center && pane.Map.Zoom == zoom && doc.Text == source,"background switch preserves viewport and coordinates");
            handler.FailLocal = true; pane.Map.Tiles.Reload(); pane.Map.RefreshScene(); owner.DrawToBitmap(bitmap,owner.ClientRectangle);
            var state = (Label)pane.Controls.Find("converter-map-status",true).Single(); MapPumpUntil(() => state.Text.Contains("Run Web Server"),"missing server shows localized setup instructions");
            int requiredHeight = TextRenderer.MeasureText(state.Text,state.Font,new Size(state.ClientSize.Width - state.Padding.Horizontal,1000),TextFormatFlags.WordBreak).Height;
            Check(state.Bottom <= pane.ClientSize.Height && state.Height - state.Padding.Vertical >= requiredHeight,"offline instructions fully visible inside preview");
            using (var paneImage = new Bitmap(pane.Width,pane.Height)) { pane.DrawToBitmap(paneImage,pane.ClientRectangle); paneImage.Save(Path.Combine(temp,"converter-navmap-offline-ru.png")); }
            Check(new Preferences(settings).ConverterBackground == TileLayer.LittleNavmapProvider,"background saved");
            background.SelectedIndex = 0; provider.SelectedItem = "Esri"; Check(pane.Map.Tiles.Provider == "Esri","satellite provider remains configurable");
            var loaded = new Preferences(settings); Check(loaded.ConverterBackground == "Satellite" && loaded.ConverterSatelliteProvider == "Esri","satellite preference saved");
        });
        Run("converter map actual dialog retains conversion output across backgrounds and clears stale results", () =>
        {
            foreach (string mode in new[] { "Coordinates","GEO → TFL","TFL → GEO" })
            {
                string source = mode == "Coordinates" ? "55.5;37.5" : mode == "GEO → TFL" ? "55;37;55;38;APRON;\n55;38;56;38;APRON;\n56;38;55;37;APRON;\n" : "STATIC;<APRON>;1;<APRON>;\n55;37;\n55;38;\n56;38;\n";
                string expected = mode == "Coordinates" ? Conversion.ConvertCoordinates(source) : mode == "GEO → TFL" ? Conversion.GeoToTfl(source) : Conversion.TflToGeo(source);
                var l = new Localization(new Preferences(Path.Combine(temp,"converter-native-" + mode.Length + ".json")) { Language = "ru" });
                using var handler = new ConverterTileHandler(); using var http = new HttpClient(handler); using var owner = new Form { Opacity = 0, ShowInTaskbar = false }; owner.Show();
                int stage = 0, ticks = 0; Exception? error = null; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                timer.Tick += (_,_) =>
                {
                    var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                    try
                    {
                        if (++ticks > 250) throw new Exception("converter dialog workflow timed out");
                        var pane = MapDescendants(window).OfType<ConverterMapPane>().Single(); var input = MapDescendants(window).OfType<RichTextBox>().Single(box => !box.ReadOnly); var output = MapDescendants(window).OfType<RichTextBox>().Single(box => box.ReadOnly);
                        if (stage == 0)
                        {
                            stage = 1; if (mode == "Coordinates") MapDescendants(window).OfType<ComboBox>().Single(combo => combo.Items.Contains("WGS-84")).SelectedItem = "WGS-84";
                            ((Button)window.AcceptButton!).PerformClick(); Check(output.Text == expected && pane.Map.UseSatellite,"conversion creates result and enables background");
                            var center = pane.Map.Center; int zoom = pane.Map.Zoom;
                            ((ComboBox)pane.Controls.Find("converter-background",true).Single()).SelectedIndex = 1;
                            Check(output.Text == expected && pane.Map.Center == center && pane.Map.Zoom == zoom,"switch does not reconvert or move result");
                        }
                        else if (stage == 1 && pane.Map.Tiles.HasVisibleTiles)
                        {
                            using var image = new Bitmap(window.Width,window.Height); window.DrawToBitmap(image,window.ClientRectangle); image.Save(Path.Combine(temp,"converter-preview-" + (mode == "Coordinates" ? "coordinates" : mode == "GEO → TFL" ? "geo-to-tfl" : "tfl-to-geo") + ".png"));
                            stage = 2; input.Text = "invalid coordinates";
                        }
                        else if (stage == 2 && output.TextLength == 0 && pane.Map.Project.Documents.Count == 0)
                        { Check(!pane.Map.Satellite,"invalid input removes stale preview points and disables tiles"); timer.Stop(); stage = 3; window.Close(); }
                    }
                    catch (Exception ex) { error = ex; timer.Stop(); window.Close(); }
                };
                timer.Start(); Dialogs.Converter(owner,l,new Document { Text = source },mode,_ => {},http); if (error != null) throw error; Check(stage == 3,"complete native converter workflow");
            }
        });
        Run("converter map connection dialog validates address and Enter saves custom server", () =>
        {
            string settings = Path.Combine(temp,"converter-address.json"); var l = new Localization(new Preferences(settings) { ConverterBackground = TileLayer.LittleNavmapProvider });
            using var owner = new Form { Opacity = 0, ShowInTaskbar = false }; using var pane = new ConverterMapPane(new SectorProject(),l); owner.Controls.Add(pane); owner.Show();
            Exception? error = null; int stage = 0, ticks = 0; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
            timer.Tick += (_,_) =>
            {
                var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return;
                try
                {
                    if (++ticks > 150) throw new Exception("connection dialog workflow timed out");
                    if (stage == 0) { stage = 1; var input = window.Content.Controls.OfType<TextBox>().Single(); input.Text = "invalid"; DialogEnter(input); }
                    else if (stage == 1 && window.Text == l.T("Error")) { stage = 2; ((Button)window.AcceptButton!).PerformClick(); }
                    else if (stage == 2 && window.Text != l.T("Error")) { stage = 3; timer.Stop(); var input = window.Content.Controls.OfType<TextBox>().Single(); input.Text = "http://localhost:9723/api/"; DialogEnter(input); }
                }
                catch (Exception ex) { error = ex; timer.Stop(); foreach (var dialog in Application.OpenForms.OfType<DialogWindow>().ToArray()) dialog.Close(); }
            };
            timer.Start(); ((Button)pane.Controls.Find("converter-map-connection",true).Single()).PerformClick(); if (error != null) throw error;
            Check(stage == 3 && l.Preferences.LittleNavmapAddress == "http://localhost:9723/" && new Preferences(settings).LittleNavmapAddress == "http://localhost:9723/","validated custom address persisted");
        });
        Run("converter map preferences keep old settings and ignore invalid stored backgrounds", () =>
        {
            string settings = Path.Combine(temp,"converter-pref.json"); File.WriteAllText(settings,"{\"language\":\"ru\",\"custom\":42,\"converterBackground\":\"wrong\",\"converterSatelliteProvider\":false,\"littleNavmapAddress\":\"file:///tmp/map\"}");
            var preferences = new Preferences(settings); Check(preferences.ConverterBackground == "Satellite" && preferences.ConverterSatelliteProvider == "Google" && preferences.LittleNavmapAddress == "http://localhost:8965/","safe defaults for existing and malformed preferences");
            preferences.ConverterBackground = TileLayer.LittleNavmapProvider; preferences.ConverterSatelliteProvider = "Yandex"; preferences.Save(); var loaded = new Preferences(settings);
            Check(loaded.Language == "ru" && loaded.ConverterBackground == TileLayer.LittleNavmapProvider && loaded.ConverterSatelliteProvider == "Yandex","settings round trip");
            using var data = System.Text.Json.JsonDocument.Parse(File.ReadAllText(settings)); Check(data.RootElement.GetProperty("custom").GetInt32() == 42,"unknown settings retained");
        });
    }
}

internal sealed class ConverterTileHandler : HttpMessageHandler
{
    readonly byte[] satellite, littleA, littleB, stale;
    int requests;
    public bool FailLocal, HoldFirst;
    public int Cancelled;
    public readonly TaskCompletionSource FirstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously), Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly System.Collections.Concurrent.ConcurrentBag<Uri> Requests = [];
    public ConverterTileHandler()
    {
        byte[] Image(Color color) { using var bitmap = new Bitmap(256,256); using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(color); using var stream = new MemoryStream(); bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png); return stream.ToArray(); }
        satellite = Image(Color.ForestGreen); littleA = Image(Color.SteelBlue); littleB = Image(Color.MediumPurple); stale = Image(Color.Red);
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        var uri = request.RequestUri!; Requests.Add(uri); int number = Interlocked.Increment(ref requests); bool local = uri.AbsolutePath.EndsWith("/api/map/image",StringComparison.Ordinal);
        try
        {
            if (HoldFirst && number == 1) { FirstStarted.TrySetResult(); await Release.Task.WaitAsync(token); }
            else await Task.Delay(5,token);
            if (local && FailLocal) return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(HoldFirst && number == 1 ? stale : local ? uri.Host == "navmap-b" ? littleB : littleA : satellite) };
            if (local) response.Headers.TryAddWithoutValidation("Image-Attributions","<a href=\"https://example.test\">Fixture map</a>"); return response;
        }
        catch (OperationCanceledException) { Interlocked.Increment(ref Cancelled); throw; }
    }
}
