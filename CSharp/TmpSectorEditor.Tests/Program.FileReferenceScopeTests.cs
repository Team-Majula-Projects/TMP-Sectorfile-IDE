using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunFileReferenceScopeTests(string temp)
    {
        Run("ISC file references alone receive file hints completion and diagnostics", () =>
        {
            const string row = "F;missing.geo;";
            var references = new Dictionary<string,GeoPoint>(StringComparer.OrdinalIgnoreCase) { ["F"] = new(37,55), ["ALPHA"] = new(38,56) };
            var hint = FormatHelp.Get("main.ISC",row,1,2)!;
            Check(Formats.IsFileReference("main.ISC","  f;\"map.geo\"; // keep") && Formats.IsFileReference("main.isc","F;"),"ISC supports case-insensitive file records and partial input");
            Check(EditorCompletion.Context("main.ISC","F;pa",4,references)?.Kind == CompletionKind.File,"ISC offers file completion");
            Check(Diagnostics.Check("main.isc",row).Any(p => p.Message == "File not found: missing.geo"),"ISC reports missing referenced files");
            Check(Diagnostics.Check("main.isc","[DEFINE]\nF;missing.def;\n").All(p => !p.Message.StartsWith("Unknown colour:")),"an ISC include in DEFINE is not a colour declaration");
            foreach (string extension in Formats.Extensions.Where(extension => extension != ".isc"))
            {
                string path = "data" + extension;
                Check(!Formats.IsFileReference(path,row),"file record disabled for " + extension);
                Check(FormatHelp.Get(path,row,1,2)?.Format != hint.Format,"native format hint replaces file hint for " + extension);
                Check(EditorCompletion.Context(path,"F;pa",4,references)?.Kind != CompletionKind.File,"file completion disabled for " + extension);
                Check(Diagnostics.Check(path,row).All(p => !p.Message.StartsWith("File not found:") && !p.Message.Contains("after F;")),"file diagnostics disabled for " + extension);
            }
            const string ndb = "F;345;N055.35.23.030;E049.18.32.800;";
            Check(!Formats.IsFileReference("main.isc",ndb) && !Formats.IsFileReference("main.isc","F;ALPHA;37;"),"inline point data named F is not an include even inside ISC");
            Check(FormatHelp.Get("main.isc","[NDB]\n" + ndb,2,0)?.Format != hint.Format,"inline NDB retains its native field hint");
            const string inlineFix = "[FIXES]\nF;AL;37;";
            Check(EditorCompletion.Context("main.isc",inlineFix,inlineFix.IndexOf("AL",StringComparison.Ordinal) + 2,references)?.Kind == CompletionKind.Point,"inline FIX data still offers coordinate point names");
            Check(Geometry.Parse("F;55;37","data.fix").Single().Vertices.Single().Point == new GeoPoint(37,55),"a FIX named F renders without a trailing separator");
            Check(Geometry.Parse(ndb,"data.ndb").Count == 1 && Diagnostics.Check("data.ndb",ndb).Count == 0,"NDB named F parses and validates normally");
            const string colourRow = "F;F;56;38;#123456;";
            Check(ColorLiterals.InRow(colourRow,path:"data.geo").Single().Text == "#123456" && ColorLiterals.InRow(colourRow,path:"main.isc").Count == 1,"data rows named F retain colour previews");
            Check(ColorLiterals.InRow("F;#123456;",path:"main.isc").Count == 0,"actual ISC include targets are not colour literals");
            var project = new SectorProject(); project.References["F"] = references["F"];
            Check(Diagnostics.Check("data.geo","F;F;56;38;UNKNOWN;",project).Any(p => p.Message == "Unknown colour: UNKNOWN"),"GEO rows named F still validate their colour field");
        });
        Run("ISC file reference loading follows nested ISC and ignores non ISC includes", () =>
        {
            string folder = Path.Combine(temp,"isc-reference-loading"); Directory.CreateDirectory(folder);
            string root = Path.Combine(folder,"main.isc"), child = Path.Combine(folder,"child.geo"), nested = Path.Combine(folder,"nested.ISC"), included = Path.Combine(folder,"included.geo"), excluded = Path.Combine(folder,"excluded.geo");
            File.WriteAllText(root,"[GEO]\nF;child.geo;\nF;nested.ISC;\n");
            File.WriteAllText(child,"F;excluded.geo;\n"); File.WriteAllText(nested,"[GEO]\nF;included.geo;\n");
            File.WriteAllText(included,"55;37;56;38;APRON;\n"); File.WriteAllText(excluded,"55;37;56;38;APRON;\n");
            var project = new SectorProject(); project.OpenSector(root);
            Check(project.Documents.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals([root,child,nested,included]),"only ISC documents can connect further files");
            Check(project.ResolveReference(root,"child.geo") == child && project.ResolveReference(child,"excluded.geo") == null,"resolver follows the same extension rule");
            Check(project.Missing.Count == 0,"data in non-ISC files does not produce missing-include warnings");
        });
        Run("ISC file references do not replace NDB tooltips or Ctrl click point navigation", () =>
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            string folder = Path.Combine(temp,"isc-reference-ui"); Directory.CreateDirectory(folder);
            string ndb = Path.Combine(folder,"beacons.ndb"), sector = Path.Combine(folder,"main.isc"), child = Path.Combine(folder,"child.geo"), settings = Path.Combine(folder,"settings.json");
            const string source = "F;345;N055.35.23.030;E049.18.32.800;\n";
            File.WriteAllText(ndb,source); File.WriteAllText(Path.Combine(folder,"345"),"// must not open\n");
            File.WriteAllText(sector,"[GEO]\nF;child.geo;\n"); File.WriteAllText(child,"55;37;56;38;APRON;\n"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(ndb); main.Editor.Focus();
            string referenceHint = FormatHelp.Get(sector,"F;child.geo;",1,0)!.Format;
            foreach (string language in new[] { "en","ru" })
            {
                main.L.Switch(language);
                string actual = (string)typeof(MainWindow).GetMethod("EditorHintText",flags)!.Invoke(main,[0])!;
                Check(!actual.Contains(referenceHint) && actual.Contains(FormatHelp.Get(ndb,source,1,0)!.Format),"NDB tooltip uses its own fields in " + language);
            }
            typeof(MainWindow).GetMethod("FollowReference",flags)!.Invoke(main,[0]);
            Check(main.Current.Path == ndb && !main.Project.Documents.ContainsKey(Path.Combine(folder,"345")),"Ctrl click never treats an NDB frequency as a file path");
            main.Editor.Select(0,main.Editor.TextLength); main.Editor.SelectedText = "F;ch"; Application.DoEvents();
            var popup = (ListBox)typeof(MainWindow).GetField("colorCompletion",flags)!.GetValue(main)!;
            Check(!popup.Visible && typeof(MainWindow).GetField("completionIndexCancellation",flags)!.GetValue(main) == null,"NDB frequency input has no file popup or background file index");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]); main.OpenFile(sector);
            typeof(MainWindow).GetMethod("FollowReference",flags)!.Invoke(main,[main.Current.Text.IndexOf("F;",StringComparison.Ordinal)]);
            Check(main.Current.Path == child,"Ctrl click continues to open a real ISC include");
        });
    }
}
