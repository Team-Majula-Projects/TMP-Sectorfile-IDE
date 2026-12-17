using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunAutomaticFigureFormatTests(string temp)
    {
        Run("automatic figure format follows the current file across tab switches and native aliases",() =>
        {
            string settings = Path.Combine(temp,"auto-figure-format.json"); new Preferences(settings) { Autosave = false,ManualFigures = true,ManualFigureTfl = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.Map.Editing = true;
            foreach (string ext in new[] { ".tfl",".geo",".plf",".fcl",".rwy",".geo",".tfl" })
            {
                string path = Path.Combine(temp,"auto-figure-format" + ext); File.WriteAllText(path,""); main.OpenFile(path); main.Map.SetTool(MapTool.Circle);
                string? expected = Formats.FigureFormat(path); Check(main.Map.AutomaticFigureFormat == expected,"format follows the active document, not layer display mode or old preferences");
                FigureMouse(main.Map,"OnMouseDownMap",new(90,90)); FigureMouse(main.Map,"OnMouseMoveMap",new(170,170)); FigureMouse(main.Map,"OnMouseUpMap",new(170,170));
                Check(main.Current.Path == path && Geometry.Objects(main.Current.Text).Count == 1,"compatible geometry is appended to the active native file without Save As");
                var shapes = Geometry.Parse(main.Current.Text,path);
                Check(shapes.Count > 0 && shapes.All(shape => shape.Polygon == (expected == ".tfl")),"serialized figure uses native file grammar");
                Check(!Diagnostics.Check(path,main.Current.Text).Any(problem => !problem.Warning),"native file remains valid");
                typeof(MainWindow).GetMethod("Undo",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main,[false]); Check(main.Current.Text.Length == 0,"automatic figure creation is still a single undo step");
            }
        });
        Run("automatic figure format opens the parameter dialog when file type is ambiguous",() =>
        {
            string settings = Path.Combine(temp,"auto-figure-unknown.json"); new Preferences(settings) { Autosave = false,ManualFigures = true }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.Map.Editing = true;
            var flags = BindingFlags.NonPublic | BindingFlags.Instance; var buttons = (Dictionary<MapTool,IconButton>)typeof(MainWindow).GetField("toolButtons",flags)!.GetValue(main)!;
            ((FlowLayoutPanel)typeof(MainWindow).GetField("mapTools",flags)!.GetValue(main)!).Visible = true;
            foreach (string? ext in new string?[] { null,".isc",".fix",".sid",".txt" })
            {
                if (ext != null) { string path = Path.Combine(temp,"auto-figure-unknown" + ext); File.WriteAllText(path,""); main.OpenFile(path); }
                Check(main.Map.AutomaticFigureFormat == null,"ambiguous document does not assume GEO from its map display mode");
                foreach (MapTool tool in new[] { MapTool.Circle,MapTool.Rectangle,MapTool.DashedCircle,MapTool.DashedRectangle })
                {
                    bool opened = false; Exception? error = null; using var timer = new System.Windows.Forms.Timer { Interval = 30 };
                    timer.Tick += (_,_) =>
                    {
                        var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; timer.Stop();
                        try { opened = true; Check(window.Content.Controls.OfType<ComboBox>().First().Items.Cast<string>().SequenceEqual(new[] { "TFL","GEO" }),"dialog allows explicit format choice"); }
                        catch (Exception ex) { error = ex; }
                        window.Close();
                    };
                    timer.Start(); buttons[tool].PerformClick(); if (error != null) throw error;
                    Check(opened && main.Current.Text.Length == 0 && !main.Current.Dirty,"cancelled fallback dialog leaves the current document intact");
                }
                // Map gestures also use the fallback if a file becomes ambiguous
                // after the tool was selected, rather than silently using a preset.
                bool gestureDialog = false; using var gestureTimer = new System.Windows.Forms.Timer { Interval = 30 };
                gestureTimer.Tick += (_,_) => { var window = Application.OpenForms.OfType<DialogWindow>().LastOrDefault(); if (window == null) return; gestureTimer.Stop(); gestureDialog = true; window.Close(); };
                main.Map.SetTool(MapTool.Circle); gestureTimer.Start(); FigureClick(main.Map,new(80,80));
                Check(gestureDialog && !main.Map.Capture && main.Current.Text.Length == 0,"unknown-format gesture prompts and does not leave mouse capture or geometry behind");
            }
        });
    }
}
