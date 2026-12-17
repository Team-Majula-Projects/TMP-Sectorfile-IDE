using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunSectionCompletionTests(string temp)
    {
        Run("section completion catalogue follows IVAO names and provides localized explanations",() =>
        {
            string[] expected = ["INFO","COLORSCHEME","PROFILE","DEFINE","AIRPORT","AIRPORTS","ELEVATION","SYMBOLS","RUNWAY","FIXES","VOR","NDB","HIGH AIRWAY","LOW AIRWAY","SID","STAR","VFRFIX","VFRROUTE","VFRENR","VFRRTEENR","HOLDENR","ARTCC","ARTCC HIGH","ARTCC LOW","AIRSPACE","AIRSPACE HIGH","AIRSPACE LOW","MVA","GEO","FILLCOLOR","TAXIWAY","GATES","ATC","ATIS"];
            Check(IscSections.All.Select(section => section.Name).SequenceEqual(expected),"documented headers include metadata and en-route VFR sections");
            Check(IscSections.Values("ar").SequenceEqual(new[] { "[ARTCC]","[ARTCC HIGH]","[ARTCC LOW]" }),"filtering is case insensitive and includes names with spaces");
            Check(IscSections.Values("AIRSPACE H").SequenceEqual(new[] { "[AIRSPACE HIGH]" }) && IscSections.Values("POLYGON").Length == 0 && IscSections.Values("AIRPSACE").Length == 0,"editor aliases and an example's misspelling are not offered");
            var l = new Localization(new Preferences(Path.Combine(temp,"section-descriptions-ru.json")) { Language = "ru" });
            foreach (var section in IscSections.All) Check(section.Description.Length > 0 && l.T(section.Description) != section.Description,"Russian explanation exists for " + section.Header);
        });
        Run("section completion contexts replace the whole header while preserving indentation comments and CRLF",() =>
        {
            var references = new Dictionary<string,GeoPoint>();
            foreach (string newline in new[] { "\n","\r\n" })
            foreach (var item in new[] { ("[|","", "[STAR]"),("  [ar|","ar","  [ARTCC HIGH]"),("\t[ART|CC HIGH] // keep","ART","\t[ARTCC HIGH] // keep"),("[AIRSPACE |LOW]  // keep","AIRSPACE ","[AIRSPACE HIGH]  // keep"),("[VFR| // keep","VFR","[VFRFIX] // keep") })
            {
                string text = "[INFO]" + newline + item.Item1 + newline + "// following row"; int caret = text.IndexOf('|'); text = text.Remove(caret,1);
                var context = EditorCompletion.Context("sample.ISC",text,caret,references)!;
                Check(context.Kind == CompletionKind.Section && context.Prefix == item.Item2,"section context for " + item.Item1);
                string value = item.Item3.TrimStart().Split(']')[0] + "]";
                string completed = text.Remove(context.Start,context.End - context.Start).Insert(context.Start,value);
                Check(completed == "[INFO]" + newline + item.Item3 + newline + "// following row","only the header is replaced and the closing bracket is not doubled");
            }
            foreach (var (path,marked) in new[] { ("x.geo","[|"),("x.sid","[SID|"),("x.isc","[INFO]|"),("x.isc","// [|"),("x.isc",";[|"),("x.isc","55;[|"),("x.isc","[GEO];|"),("x.isc","[A[|"),("x.isc","|["),("x.isc","[GEO] // [|"),("x.isc","[НЕ|"),("x.isc","[AR_T|"),("x.isc","F;folder/[|") })
            {
                int caret = marked.IndexOf('|'); var context = EditorCompletion.Context(path,marked.Remove(caret,1),caret,references);
                Check(context?.Kind != CompletionKind.Section,"no header popup in data comments closed headers or other formats: " + marked);
            }
        });
        Run("section completion native typing shows explanations accepts Tab Enter Escape and supports one undo",() =>
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            bool Key(MainWindow main,Keys key)
            {
                object[] args = [Message.Create(main.Editor.Handle,0x100,(nint)key,0),key];
                return (bool)typeof(MainWindow).GetMethod("ProcessCmdKey",flags)!.Invoke(main,args)!;
            }
            void Refresh(MainWindow main) => typeof(MainWindow).GetMethod("UpdateColorCompletion",flags)!.Invoke(main,null);
            foreach (string language in new[] { "en","ru" })
            {
                string path = Path.Combine(temp,"section-ui-" + language + ".isc"),settings = Path.Combine(temp,"section-ui-" + language + ".json");
                const string initial = "[INFO]\n55\n37\n60\n40\n0\n"; File.WriteAllText(path,initial); new Preferences(settings) { Autosave = false,Language = language }.Save();
                using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false,Size = new(1440,900) }; main.Show(); main.OpenFile(path,true);
                var popup = (ListBox)typeof(MainWindow).GetField("colorCompletion",flags)!.GetValue(main)!;
                main.Editor.Focus(); main.Editor.Select(main.Editor.TextLength,0); main.Editor.SelectedText = "["; Application.DoEvents();
                Check(popup.Visible && popup.Items.Count == IscSections.All.Count && popup.Items.Contains("[HOLDENR]") && popup.Items.Contains("[VFRENR]"),"typing an opening bracket automatically shows the documented sections");
                Check(popup.DrawMode == DrawMode.OwnerDrawFixed && popup.ItemHeight >= popup.Font.Height * 2 && popup.Parent!.ClientRectangle.Contains(popup.Bounds),"each header has a visible explanation row within editor bounds");
                Check(popup.AccessibleName == main.L.T("ISC sections"),"the popup is identified as section completion");
                using (var bitmap = new Bitmap(popup.Width,popup.Height)) { popup.DrawToBitmap(bitmap,popup.ClientRectangle); bitmap.Save(Path.Combine(temp,"section-popup-" + language + ".png")); }
                typeof(MainWindow).GetMethod("SectionCompletionHint",flags)!.Invoke(main,[popup,new MouseEventArgs(MouseButtons.None,0,8,popup.ItemHeight / 2,0)]);
                var tips = (ToolTip)typeof(MainWindow).GetField("tooltips",flags)!.GetValue(main)!;
                Check(tips.GetToolTip(popup) == "[INFO]\n" + string.Format(main.L.T("Already installed on line {0}."),1) + "\n" + main.L.T(IscSections.All[0].Description),"hover reveals the occupied status and complete localized explanation even in a narrow pane");
                main.Editor.SelectedText = "ar"; Application.DoEvents();
                Check(popup.Items.Cast<string>().SequenceEqual(new[] { "[ARTCC]","[ARTCC HIGH]","[ARTCC LOW]" }),"further typing filters section names");
                Check(Key(main,Keys.Down) && popup.SelectedItem as string == "[ARTCC HIGH]","arrow keys navigate the section list");
                Check(Key(main,Keys.Tab) && main.Current.Text == initial + "[ARTCC HIGH]" && !popup.Visible && main.Editor.Focused,"Tab inserts the actual header without its explanation and retains focus");
                typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]); Check(main.Current.Text == initial + "[ar","one undo restores the typed prefix");
                string mid = initial + "  [staOLD] // keep"; main.ApplyText(main.Current,mid); main.Editor.Select(mid.IndexOf("staOLD",StringComparison.Ordinal) + 3,0); Refresh(main);
                Check(Key(main,Keys.Enter) && main.Current.Text == initial + "  [STAR] // keep","Enter replaces the suffix and existing closing bracket without adding a newline");
                main.ApplyText(main.Current,initial + "["); main.Editor.Select(main.Editor.TextLength,0); Refresh(main);
                Check(Key(main,Keys.Escape) && !popup.Visible && main.Current.Text == initial + "[","Escape dismisses suggestions without editing");
                main.ApplyText(main.Current,initial + "[DEFINE]\nC;<AP"); main.Editor.Select(main.Editor.TextLength,0); Refresh(main);
                Check(popup.Visible && popup.DrawMode == DrawMode.Normal && popup.Items.Contains("<APRON>"),"ordinary colour completion keeps its original compact rendering");
                Check(File.ReadAllText(path) == initial,"suggestions never save the file");
            }
        });
    }
}
