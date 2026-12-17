using System.Reflection;
using System.Text;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    static void RunObjectColorTests(string temp)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Run("object colour replaces only native polygon fields and preserves metadata comments and neighbours", () =>
        {
            foreach (string extension in new[] { ".tfl",".isc" })
            {
                string first = Geometry.WrapObject("// @figure-center rectangle 4 2 1 0.5 0\nSTATIC; <APRON> ;2;#abcdef; // APRON and #abcdef stay here\n55;37;\n55;38;\n56;38;\n56;37;\n");
                string other = Geometry.WrapObject(Geometry.Serialize([new(37,54),new(38,54),new(38,53)],true,"APRON"));
                string text = (extension == ".isc" ? "[DEFINE]\nNOTE;#112233;\n[FILLCOLOR]\n" : "") + first + other;
                var range = Geometry.Objects(text)[0]; string changed = ObjectColors.Replace(text,"test" + extension,range,"WHITE");
                Check(changed == text.Replace("STATIC; <APRON> ;2;#abcdef;","STATIC; <WHITE> ;2;WHITE;"),"only fill and outline of selected object change");
                Check(ObjectColors.First(changed,"test" + extension,Geometry.Objects(changed)[0]) == "<WHITE>","current object colour available");
                var before = Geometry.Parse(text,"test" + extension); var after = Geometry.Parse(changed,"test" + extension);
                Check(before.SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point).SequenceEqual(after.SelectMany(shape => shape.Vertices).Select(vertex => vertex.Point)),"coordinates preserved");
                Check(changed.EndsWith(other) && changed.Contains("// APRON and #abcdef stay here"),"comments and neighbouring object preserved");
                Check(FigureCenters.Find(changed,after).Count == 1,"figure centre annotation remains valid");
            }
        });
        Run("object colour edits every GEO dash with correct field syntax and retains comments", () =>
        {
            string body = "// preserve APRON\r\n55;37;55;38;APRON; // APRON stays\r\n55;38;56;39;\r\n56;39;56;40;; // empty colour\r\n56;40;57;41 // no separator\r\n";
            string text = "// @object begin test\r\n" + body + "// @object end test\r\n";
            string changed = ObjectColors.Replace(text,"test.geo",Geometry.Objects(text)[0],"#12ABEF");
            Check(changed.Contains("55;37;55;38;#12ABEF; // APRON stays\r\n") && changed.Contains("55;38;56;39;#12ABEF;\r\n") &&
                changed.Contains("56;39;56;40;#12ABEF; // empty colour\r\n") && changed.Contains("56;40;57;41;#12ABEF; // no separator\r\n"),"all existing empty and omitted colours are written in field five");
            Check(Geometry.Parse(changed,"test.geo").All(shape => shape.Outline == "#12ABEF"),"renderer sees chosen colour on every segment");
            foreach (bool tfl in new[] { false,true })
            {
                string extension = tfl ? ".tfl" : ".geo";
                string drawing = Geometry.WrapObject(FigureCenters.Annotate(Figures.DashedOutline(Figures.Circle(new(37.5,55.5),100),19,tfl,"APRON"),extension,"circle",new(37.5,55.5)));
                string result = ObjectColors.Replace(drawing,"dashes" + extension,Geometry.Objects(drawing)[0],"%12:34:56");
                Check(StrokeComponents(result,extension) == 19 && Geometry.Objects(result).Count == 1,"dash count and grouping preserved");
                Check(Geometry.Parse(result,"dashes" + extension).All(shape => (tfl ? shape.Fill.Trim('<','>') : shape.Outline) == "%12:34:56"),"every dash recoloured");
                Check(FigureCenters.Find(result,Geometry.Parse(result,"dashes" + extension)).Count == 1,"centre remains available");
                Check(!Diagnostics.Check("dashes" + extension,result).Any(),"native colour syntax valid");
            }
        });
        Run("object colour UI selection dropdown and typed HEX commit once and undo redo retain selection", () =>
        {
            string settings = Path.Combine(temp,"object-colour-ui.json"), path = Path.Combine(temp,"object-colour-ui.tfl");
            string original = Geometry.WrapObject(Geometry.Serialize(Figures.Circle(new(37.5,55.5),100),true,"APRON"));
            File.WriteAllText(path,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true;
            ((FlowLayoutPanel)typeof(MainWindow).GetField("mapTools",flags)!.GetValue(main)!).Visible = true;
            main.Map.SetTool(MapTool.Select); Check(main.Map.SelectObject(main.Current,1),"object selected");
            var choice = (ComboBox)typeof(MainWindow).GetField("colorChoice",flags)!.GetValue(main)!;
            Check(choice.Text == "<APRON>" && main.Map.SelectedObjectColor == "<APRON>","selection shows actual figure colour");
            string defaultColor = main.Map.DrawingColor; choice.Focus(); choice.SelectedItem = "<TAXIWAY>";
            typeof(ComboBox).GetMethod("OnSelectionChangeCommitted",flags)!.Invoke(choice,[EventArgs.Empty]);
            Check(main.Current.Text != original && main.Map.SelectedObjectColor == "<TAXIWAY>" && main.Map.HasSelectedObject,"dropdown recolours selected object and retains selection");
            Check(main.Map.DrawingColor == defaultColor,"selection display does not overwrite drawing default");
            bool Press(Keys key)
            { var message = Message.Create(choice.Handle,0x100,(nint)(key & Keys.KeyCode),0); return (bool)typeof(MainWindow).GetMethod("ProcessCmdKey",flags)!.Invoke(main,[message,key])!; }
            Check(Press(Keys.Control | Keys.Z) && main.Current.Text == original && choice.Text == "<APRON>","one Ctrl+Z from colour field restores complete original");
            Check(Press(Keys.Control | Keys.Y) && main.Map.SelectedObjectColor == "<TAXIWAY>","redo works while field retains focus");
            string beforeTyping = main.Current.Text; choice.Text = "12abef"; Check(main.Current.Text == beforeTyping,"typing does not create partial colour edits");
            typeof(Control).GetMethod("OnKeyDown",flags)!.Invoke(choice,[new KeyEventArgs(Keys.Enter)]);
            Check(main.Map.SelectedObjectColor == "<#12ABEF>" && main.Current.Text.Contains("<#12ABEF>"),"Enter commits canonical HEX to selected figure");
            Check(Press(Keys.Control | Keys.Z) && main.Current.Text == beforeTyping,"one undo reverts whole typed colour change");
            string stable = main.Current.Text; choice.Text = "UNKNOWN_COLOUR_123"; typeof(MainWindow).GetMethod("CommitMapColor",flags)!.Invoke(main,[]);
            Check(main.Current.Text == stable,"unknown colour cannot alter selected object");
            main.Map.Cancel(); Check(!main.Map.HasSelectedObject && choice.Text == "<" + defaultColor + ">","clearing selection restores drawing colour display");
        });
        Run("object colour changes only selected object across files and survives save reload and view mode", () =>
        {
            string settings = Path.Combine(temp,"object-colour-files.json"), firstPath = Path.Combine(temp,"object-colour-first.geo"), secondPath = Path.Combine(temp,"object-colour-second.geo");
            string original = Geometry.WrapObject(Geometry.Serialize(Figures.Rectangle(new(37.5,55.5),200,100),false,"APRON",true));
            File.WriteAllText(firstPath,original); File.WriteAllText(secondPath,original); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(firstPath); var first = main.Current; main.OpenFile(secondPath);
            main.Map.Editing = true; main.Map.SetTool(MapTool.Select); main.Map.SelectObject(first,1);
            Check(main.Map.RecolorSelected("#FF0088") && main.Current == first,"selection in another layer activates correct source file");
            Check(main.Project.Documents[secondPath].Text == original && File.ReadAllText(firstPath) == original,"other file and unsaved disk remain unchanged");
            Check(main.Save() && Geometry.Parse(Document.Read(firstPath).Text,firstPath).All(shape => shape.Outline == "#FF0088"),"saved recolour reloads with native geometry");
            main.Map.Editing = false; Check(!main.Map.RecolorSelected("WHITE"),"view mode cannot recolour selection");
        });
        Run("object colour swatch opens native picker and Cancel preserves selected figure", () =>
        {
            string settings = Path.Combine(temp,"object-colour-picker.json"), path = Path.Combine(temp,"object-colour-picker.tfl");
            string text = Geometry.WrapObject(Geometry.Serialize(Figures.Rectangle(new(37.5,55.5),200,100),true,"APRON")); File.WriteAllText(path,text); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0, ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Map.Editing = true; main.Map.SetTool(MapTool.Select); main.Map.SelectObject(main.Current,1);
            bool opened = false; uint thread = GetCurrentThreadId();
            using var timer = new System.Windows.Forms.Timer { Interval = 40 };
            timer.Tick += (_,_) => EnumPickerWindows((window,_) =>
            {
                if (!IsTestPicker(window)) return true;
                Check(IsInteractiveWindowEnabled(main.Handle),"editor stays enabled underneath the colour picker");
                var name = new StringBuilder(64); GetClassName(window,name,name.Capacity); if (name.ToString() != "#32770") return true;
                opened = true; timer.Stop(); PostMessage(window,0x10,0,0); return false;
            },0);
            timer.Start(); typeof(MainWindow).GetMethod("ChooseMapColor",flags)!.Invoke(main,[]);
            Check(opened && main.Current.Text == text && !main.Current.Dirty && main.Map.HasSelectedObject,"picker cancel leaves text geometry and selection intact");
        });
    }
}
