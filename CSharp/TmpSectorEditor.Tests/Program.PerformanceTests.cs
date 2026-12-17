using System.Diagnostics;
using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static int RunClosePerformanceTests()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        string folder = Path.Combine(Path.GetTempPath(),"sector-close-performance-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string large = Path.Combine(folder,"large.geo"), small = Path.Combine(folder,"small.geo"), settings = Path.Combine(folder,"settings.json");
        File.WriteAllText(large,string.Concat(Enumerable.Repeat("55.5;37.5;55.501;37.501;APRON;\n",80000))); File.WriteAllText(small,"55;37;56;38;APRON;\n");
        new Preferences(settings) { Autosave = false }.Save();
        using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); Application.DoEvents();
        main.OpenFile(large); main.OpenFile(small);
        var settle = Stopwatch.StartNew(); while (settle.ElapsedMilliseconds < 2200) { Application.DoEvents(); Thread.Sleep(10); }
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        void Close(string label)
        {
            var background = typeof(MapCanvas).GetField("background",flags)!.GetValue(main.Map);
            var watch = Stopwatch.StartNew(); typeof(MainWindow).GetMethod("CloseEditorTab",flags)!.Invoke(main,[main.Current]); Application.DoEvents(); watch.Stop();
            Console.WriteLine($"PERF {label}: {watch.Elapsed.TotalMilliseconds:F1} ms; map cache retained: {ReferenceEquals(background,typeof(MapCanvas).GetField("background",flags)!.GetValue(main.Map))}");
        }
        Close("close tab revealing 80,000 rows"); Close("close last text tab");
        Console.WriteLine("Performance artifacts: " + folder); return 0;
    }
    static int RunPerformanceTests()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        string folder = Path.Combine(Path.GetTempPath(), "sector-performance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string text = string.Concat(Enumerable.Repeat("55.5;37.5;55.501;37.501;APRON;\n", 10000));
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        void Measure(string label, Action action)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
            action(); watch.Stop();
            Console.WriteLine($"PERF {label}: {watch.Elapsed.TotalMilliseconds:F1} ms; {(GC.GetAllocatedBytesForCurrentThread() - allocated) / 1024d:F0} KiB on UI thread");
        }
        string settings = Path.Combine(folder, "settings.json");
        new Preferences(settings) { Autosave = false }.Save();
        using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 };
        main.Show(); Application.DoEvents();
        for (int i = 0; i < 4; i++) { string path = Path.Combine(folder, $"layer{i}.geo"); File.WriteAllText(path, text); main.Project.Open(path); }
        Measure("open 10,000 rows / 4 layers", () => { main.OpenFile(Path.Combine(folder, "layer0.geo")); Application.DoEvents(); });
        Measure("map full redraw / 40,000 segments", () => { main.Map.RefreshScene(); main.Map.Update(); });
        Measure("reload text control", () => typeof(MainWindow).GetMethod("SetDocument", flags)!.Invoke(main, [main.Current]));
        Measure("10 unchanged symbol refreshes", () => { for (int i = 0; i < 10; i++) main.Project.RefreshSymbols(); });
        Measure("parse 10,000 GEO rows", () => Geometry.Parse(text, "test.geo"));
        Measure("diagnostics 10,000 GEO rows", () => Diagnostics.Check("test.geo", text, main.Project));
        Measure("5 visible highlights", () => { for (int i = 0; i < 5; i++) typeof(MainWindow).GetMethod("HighlightVisible", flags)!.Invoke(main, null); });
        main.Editor.Select(0, 0);
        Measure("20 character insertions", () => { for (int i = 0; i < 20; i++) main.Editor.SelectedText = "x"; });
        Measure("refresh after typing", () => typeof(MainWindow).GetMethod("RefreshDocument", flags)!.Invoke(main, null));
        main.Current.Text = main.Current.Original;
        Console.WriteLine("Performance artifacts: " + folder);
        return 0;
    }
}
