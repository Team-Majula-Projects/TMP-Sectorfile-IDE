using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint = "IsWindowEnabled")]
    static extern bool MapSettingsWindowEnabled(nint window);
    static void RunModelessMapSettingsTests(string temp)
    {
        Run("modeless map settings keep editing panning drawing and live options available",() =>
        {
            string path = Path.Combine(temp,"modeless-settings.geo"),settings = Path.Combine(temp,"modeless-settings.json");
            const string original = "55;37;55.001;37.001;APRON;\n"; File.WriteAllText(path,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path);
            int restored = 0,loaded = 0;
            var window = Dialogs.MapSettings(main,main.L,main.Map,() => restored++,() => loaded++);
            Check(window.Visible && !window.Modal && window.Owner == main && MapSettingsWindowEnabled(main.Handle),"settings are owned and modeless and the native main window stays enabled");
            var duplicate = Dialogs.MapSettings(main,main.L,main.Map,() => restored += 100);
            Check(ReferenceEquals(window,duplicate) && Application.OpenForms.OfType<DialogWindow>().Count(form => form.Text == "Map settings") == 1,"both settings entry points reuse one window");
            main.Editor.Focus(); Check(main.Editor.ContainsFocus,"editor can receive focus while settings remain visible");
            main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "// edit while settings are open\n";
            Check(main.Current.Text.Contains("edit while settings") && window.Visible,"typing remains synchronized to the document");
            var combos = window.Content.Controls.OfType<ComboBox>().ToArray(); combos[0].SelectedIndex = 1;
            var vertices = window.Content.Controls.OfType<CheckBox>().Single(box => box.Text == main.L.T("Show vertices")); vertices.Checked = true;
            var slider = window.Content.Controls.OfType<TrackBar>().Single(); slider.Value = 175;
            Check(main.Preferences.ManualFigures && main.Map.AutomaticFigureFormat == ".geo" && main.Map.ShowVertices && Math.Abs(main.Map.Tiles.Contrast - 1.75f) < .001,"options apply immediately without closing settings");
            window.Content.Controls.OfType<Button>().Single(button => button.Text == "Restore default colour scheme").PerformClick();
            window.Content.Controls.OfType<Button>().Single(button => button.Text == "Load colour scheme…").PerformClick();
            Check(restored == 1 && loaded == 1,"original colour actions remain wired when reopening existing settings");
            main.Map.Editing = true; main.Map.SetTool(MapTool.Pan); var center = main.Map.Center;
            FigureMouse(main.Map,"OnMouseDownMap",new(70,70),MouseButtons.Right); FigureMouse(main.Map,"OnMouseMoveMap",new(100,100),MouseButtons.Right); FigureMouse(main.Map,"OnMouseUpMap",new(100,100),MouseButtons.Right);
            Check(main.Map.Center != center && window.Visible,"map can pan with settings open");
            main.Map.SetTool(MapTool.Circle); FigureClick(main.Map,new(50,50)); FigureMouse(main.Map,"OnMouseMoveMap",new(110,110),MouseButtons.None);
            main.L.Switch("ru");
            Check(window.Text == main.L.T("Map settings") && combos[0].Text == main.L.T("Draw on map"),"settings translate when language is switched from the main window");
            Check(typeof(MapCanvas).GetField("figureAnchor",BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main.Map) != null,"translation does not cancel an in-progress drawing");
            main.Map.FinishDrawing(); Check(Geometry.Objects(main.Current.Text).Count == 1 && window.Visible,"manual drawing commits to the editor without closing settings");
            ((Button)window.AcceptButton!).PerformClick(); Check(window.IsDisposed && MapSettingsWindowEnabled(main.Handle),"Close only disposes settings");
            using var reopened = Dialogs.MapSettings(main,main.L,main.Map,() => {});
            Check(!ReferenceEquals(reopened,window) && reopened.Visible,"settings can reopen after being closed"); reopened.Close();
            Check(File.ReadAllText(path) == original,"modeless edits still respect manual saving");
        });
        Run("map settings select and remember the satellite imagery provider",() =>
        {
            string settings = Path.Combine(temp,"map-provider.json");
            File.WriteAllText(settings,"{\"mapSatelliteProvider\":false,\"converterSatelliteProvider\":\"Yandex\"}");
            var l = new Localization(new Preferences(settings));
            using var handler = new ConverterTileHandler();
            using var http = new HttpClient(handler);
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false,ClientSize = new(420,420) };
            using var map = new MapCanvas(new SectorProject(),l,http) { Dock = DockStyle.Fill };
            owner.Controls.Add(map); owner.Show(); map.FocusPoint(new(37.5,55.5));
            using var window = Dialogs.MapSettings(owner,l,map,() => {});
            var provider = window.Content.Controls.OfType<ComboBox>().Single(box => box.Name == "map-satellite-provider");
            Check(provider.Items.Cast<string>().SequenceEqual(TileLayer.Providers) && provider.Text == "Google","the default and all supported providers are visible");
            var center = map.Center; int zoom = map.Zoom;
            provider.SelectedItem = "Yandex";
            Check(map.Tiles.Provider == "Yandex" && !map.Satellite && handler.Requests.IsEmpty,"selecting a source works with imagery disabled");
            window.Content.Controls.OfType<CheckBox>().Single(box => box.Text == l.T("Satellite imagery")).Checked = true;
            using var bitmap = new Bitmap(map.Width,map.Height);
            map.DrawToBitmap(bitmap,map.ClientRectangle);
            MapPumpUntil(() => handler.Requests.Any(uri => uri.Host == "sat01.maps.yandex.net"),"map requests imagery from the chosen provider");
            provider.SelectedItem = "Esri";
            map.DrawToBitmap(bitmap,map.ClientRectangle);
            MapPumpUntil(() => handler.Requests.Any(uri => uri.Host == "services.arcgisonline.com"),"changing the setting refreshes visible imagery");
            Check(map.Center == center && map.Zoom == zoom,"switching imagery preserves map position and zoom");
            l.Switch("ru");
            Check(window.Content.Controls.OfType<Label>().Any(label => label.Text == "Источник спутниковых снимков"),"provider label follows the interface language");
            using var restarted = new MainWindow(settings);
            Check(restarted.Map.Tiles.Provider == "Esri" && restarted.Preferences.ConverterSatelliteProvider == "Yandex","the main map restores its settings independently of the converter");
        });
        Run("modeless map settings close with their map or owner and retain Escape support",() =>
        {
            var l = new Localization(new Preferences(Path.Combine(temp,"modeless-settings-owner.json")));
            using var owner = new Form { Opacity = 0,ShowInTaskbar = false }; owner.Show();
            var map = new MapCanvas(new SectorProject(),l); owner.Controls.Add(map);
            var window = Dialogs.MapSettings(owner,l,map,() => {}); map.Dispose(); Check(window.IsDisposed,"map disposal closes its settings and releases callbacks");
            using var secondMap = new MapCanvas(new SectorProject(),l); owner.Controls.Add(secondMap);
            var secondWindow = Dialogs.MapSettings(owner,l,secondMap,() => {});
            typeof(DialogWindow).GetMethod("ProcessDialogKey",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(secondWindow,[Keys.Escape]);
            Check(secondWindow.IsDisposed,"Escape closes modeless settings");
            var last = Dialogs.MapSettings(owner,l,secondMap,() => {}); owner.Close(); Check(last.IsDisposed,"owner closure leaves no detached settings window");
            l.Switch("ru");
        });
    }
}
