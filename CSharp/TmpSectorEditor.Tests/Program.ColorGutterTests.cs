using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    delegate bool ColorWindowCallback(nint window, nint parameter);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, ColorWindowCallback callback, nint parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint window, StringBuilder text, int count);
    [DllImport("user32.dll")] static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll",EntryPoint="EnumWindows")] static extern bool EnumPickerWindows(ColorWindowCallback callback,nint parameter);
    [DllImport("user32.dll",EntryPoint="GetWindowThreadProcessId")] static extern uint PickerProcess(nint window,out uint process);
    static bool IsTestPicker(nint window) { PickerProcess(window,out uint process); return process == Environment.ProcessId; }
    static void RunColorGutterTests(string temp)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        Run("color gutter parses IVAO HEX alpha and RGB without comments or references", () =>
        {
            const string row = "  LABEL; #18b76c ; %48:98:0 ; 24, 183,108; #08466717; <#112233>; 0x123456; $00112233; clWhite; // #ABCDEF";
            var colors = ColorLiterals.InRow(row,41);
            Check(colors.Count == 7,"all explicit colour formats found, named colours and comments excluded");
            foreach (var color in colors) Check(row.Substring(color.Offset - 41,color.Length) == color.Text,"exact original source span");
            Check(colors[0].Color.ToArgb() == Color.FromArgb(24,183,108).ToArgb() && colors[2].Color == colors[0].Color,"HEX and comma RGB agree");
            Check(colors[3].Color.A == 8 && colors[3].Color.R == 0x46 && colors[3].Color.G == 0x67 && colors[3].Color.B == 0x17,"AARRGGBB keeps its opacity");
            foreach (string source in new[] { "// #FF0000", "; #FF0000", "F;#ABCDEF;", "[DEFINE]", "A;#GG0000;", "A;%256:0:0;", "A;256,0,0;", "A;<APRON>;", "55.5;37.5;56;38;APRON;" })
                Check(ColorLiterals.InRow(source,path:"colours.isc").Count == 0,"not a literal colour: " + source);
        });
        Run("color gutter replacement retains RGB notation HEX case alpha and wrappers", () =>
        {
            var chosen = Color.FromArgb(10,188,222);
            foreach (var (source,expected) in new[] {
                ("#AABBCC","#0ABCDE"), ("#aabbcc","#0abcde"), ("#08aabbcc","#080abcde"),
                ("%70:%210:%35","%10:%188:%222"), ("%70: 210 :35","%10: 188 :222"),
                ("70, 210 ,35","10, 188 ,222"), ("0X112233","0X0ABCDE"),
                ("$00112233","$00DEBC0A"), ("$FF112233","$FF0ABCDE"), ("<#aabbcc>","<#0abcde>"), ("#abc","#0abcde") })
                Check(ColorLiterals.InRow(source).Single().WithColor(chosen) == expected,"preserved notation: " + source);
            Check(ColorLiterals.InRow("#abc").Single().WithColor(Color.FromArgb(17,34,51)) == "#123","short HEX retained when representable");
            Check(ColorLiterals.InRow("#FF4455f0").Single().WithColor(Color.FromArgb(0x44,0x55,0xf0)) == "#FF4455f0","confirming the same RGB keeps original casing and text intact");
        });
        Run("color gutter comma RGB works in DEFINE GEO and TFL geometry", () =>
        {
            Check(Formats.ColorValue("24,183,108") == "#18B76C" && Formats.ColorValue("%24: %183:108") == "#18B76C","documented RGB spellings");
            const string polygon = "STATIC;24,183,108;1;0,0,0;\n55;37;\n55;38;\n56;38;\n";
            var shapes = Geometry.Parse(polygon,"rgb.tfl");
            Check(shapes.Count == 1 && shapes[0].Polygon && shapes[0].Vertices.Count == 3,"RGB header is not mistaken for coordinates");
            Check(Formats.ResolveColor(shapes[0].Fill,new Dictionary<string,string>()).ToArgb() == Color.FromArgb(24,183,108).ToArgb(),"polygon uses the intended RGB");
            Check(!Diagnostics.Check("rgb.tfl",polygon).Any(),"valid RGB polygon diagnostics");
            var project = new SectorProject(); var doc = new Document { Text = "[DEFINE]\nCUSTOM;24,183,108;\n[GEO]\n55;37;56;38;CUSTOM;\n" };
            doc.Relocate(Path.Combine(temp,"rgb-define.isc")); project.Documents[doc.Path!] = doc; project.RefreshSymbols();
            Check(project.Colors["CUSTOM"] == "#18B76C" && project.Shapes(doc).Count == 1,"DEFINE and dependent geometry resolve RGB");
        });
        Run("color gutter draws and hit tests independent visible colour squares", () =>
        {
            string path = Path.Combine(temp,"gutter-colors.def"); const string text = "RED;#FF0000;\nRGB;%24:183:108;\nSTATIC;#00FF00;1;#0000FF;\n// COMMENT;#FFFFFF;\nEXTRA;#111111;#222222;#333333;\n"; File.WriteAllText(path,text);
            using var main = new MainWindow(Path.Combine(temp,"gutter-colors-settings.json")) { ShowInTaskbar = false, Opacity = 0 };
            main.Show(); main.OpenFile(path); Application.DoEvents();
            var gutter = (Panel)typeof(MainWindow).GetField("gutter",flags)!.GetValue(main)!;
            var draw = typeof(MainWindow).GetMethod("DrawGutter",flags)!;
            using var bitmap = new Bitmap(250,gutter.Height); using var graphics = Graphics.FromImage(bitmap);
            using var args = new PaintEventArgs(graphics,new Rectangle(Point.Empty,bitmap.Size)); draw.Invoke(main,[gutter,args]); draw.Invoke(main,[gutter,args]);
            Point PointFor(int line, int slot)
            {
                int y = main.Editor.GetPositionFromCharIndex(main.Editor.GetFirstCharIndexFromLine(line)).Y;
                var bounds = (Rectangle)typeof(MainWindow).GetMethod("ColorSwatchBounds",flags)!.Invoke(main,[slot,y,TextRenderer.MeasureText("0",main.Editor.Font).Height])!;
                return new(bounds.Left + bounds.Width / 2,bounds.Top + bounds.Height / 2);
            }
            IReadOnlyList<ColorLiteral> At(Point point) => (IReadOnlyList<ColorLiteral>)typeof(MainWindow).GetMethod("GutterColorsAt",flags)!.Invoke(main,[point])!;
            Point red = PointFor(0,0); Check(bitmap.GetPixel(red.X,red.Y).ToArgb() == Color.Red.ToArgb(),"square is painted in its actual colour");
            Check(At(red).Single().Text == "#FF0000" && At(PointFor(2,0)).Single().Text == "#00FF00" && At(PointFor(2,1)).Single().Text == "#0000FF","each square targets its own token");
            Check(At(PointFor(3,0)).Count == 0 && At(new(gutter.Width - 2,red.Y)).Count == 0,"comments and line numbers do not activate picker");
            Check(At(PointFor(4,1)).Select(c => c.Text).SequenceEqual(new[] { "#222222", "#333333" }),"overflow gives access to every additional colour");
            bitmap.Save(Path.Combine(temp,"colour-gutter.png"));
            using var window = new Bitmap(main.Width,main.Height); main.DrawToBitmap(window,new Rectangle(Point.Empty,window.Size)); window.Save(Path.Combine(temp,"colour-gutter-window.png"));
        });
        Run("color gutter edits one token preserves selection and supports undo redo save", () =>
        {
            string path = Path.Combine(temp,"gutter-edit.def"); const string text = "A;#fff; // заметка 😀\nB;%24: 183 :108;\nC;#08466717;\n"; File.WriteAllText(path,text);
            string settings = Path.Combine(temp,"gutter-edit-settings.json"); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(path);
            int caret = text.IndexOf("B;",StringComparison.Ordinal); main.Editor.Select(caret,2);
            var literal = ColorLiterals.InRow(text.AsSpan(0,text.IndexOf('\n'))).Single();
            var replace = typeof(MainWindow).GetMethod("ReplaceEditorColor",flags)!;
            Check((bool)replace.Invoke(main,[literal,Color.FromArgb(1,2,3)])!,"replacement accepted");
            string expected = text.Replace("#fff","#010203");
            Check(main.Current.Text == expected && main.Editor.Text == expected,"only the selected literal changes");
            Check(main.Editor.SelectionStart == caret + 3 && main.Editor.SelectionLength == 2,"selection follows changed token length");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[false]); Check(main.Current.Text == text,"one undo restores the original colour");
            typeof(MainWindow).GetMethod("Undo",flags)!.Invoke(main,[true]); Check(main.Current.Text == expected,"redo restores the chosen colour");
            Check(!(bool)replace.Invoke(main,[literal,Color.Red])!,"stale source span rejected");
            Check(main.Save() && File.ReadAllText(path) == expected && File.ReadAllText(main.Current.LastBackupPath!) == text && !File.Exists(path + ".bak"),"normal save and central backup protection retained");
        });
        Run("color gutter click opens native picker and Cancel leaves file untouched", () =>
        {
            string path = Path.Combine(temp,"gutter-picker.def"); const string text = "A;#FF0000;\n"; File.WriteAllText(path,text);
            using var main = new MainWindow(Path.Combine(temp,"gutter-picker-settings.json")) { ShowInTaskbar = false, Opacity = 0 }; main.Show(); main.OpenFile(path); Application.DoEvents();
            int y = main.Editor.GetPositionFromCharIndex(0).Y;
            var bounds = (Rectangle)typeof(MainWindow).GetMethod("ColorSwatchBounds",flags)!.Invoke(main,[0,y,TextRenderer.MeasureText("0",main.Editor.Font).Height])!;
            bool opened = false; uint thread = GetCurrentThreadId();
            using var close = new System.Windows.Forms.Timer { Interval = 40 };
            close.Tick += (_,_) => EnumPickerWindows((window,_) =>
            {
                if (!IsTestPicker(window)) return true;
                Check(IsInteractiveWindowEnabled(main.Handle),"editor stays enabled underneath the colour picker");
                var name = new StringBuilder(64); GetClassName(window,name,name.Capacity);
                if (name.ToString() != "#32770") return true;
                opened = true; close.Stop(); PostMessage(window,0x10,0,0); return false;
            },0);
            close.Start();
            typeof(MainWindow).GetMethod("GutterMouseDown",flags)!.Invoke(main,[main,new MouseEventArgs(MouseButtons.Left,1,bounds.Left + 2,bounds.Top + 2,0)]);
            Check(opened && main.Current.Text == text && !main.Current.Dirty && File.ReadAllText(path) == text,"native picker opened and cancellation made no edits");
        });
    }
}
