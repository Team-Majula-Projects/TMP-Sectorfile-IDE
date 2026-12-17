using System.Reflection;
using TmpSectorEditor;
using TmpSectorEditor.Core;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint = "GetCaretPos")]
    static extern bool GetSelectionTestCaret(out Point point);
    sealed class SelectionWriteSpy : NativeWindow,IDisposable
    {
        public int SelectionWrites,TextWrites;
        public SelectionWriteSpy(nint handle) => AssignHandle(handle);
        protected override void WndProc(ref Message message)
        {
            if (message.Msg is 0xB1 or 0x437) SelectionWrites++;
            if (message.Msg is 0xC or 0xC2 or 0x449) TextWrites++;
            base.WndProc(ref message);
        }
        public void Dispose() => ReleaseHandle();
    }
    static void RunTextSelectionTests(string temp)
    {
        Run("editor reverse selection keeps its active end across scrolling and syntax updates",() =>
        {
            string path = Path.Combine(temp,"drag-scroll.geo"),settings = Path.Combine(temp,"drag-scroll.json");
            string text = string.Concat(Enumerable.Range(0,2000).Select(i => $"55.5;37.5;55.501;37.501;#12AB34;// {i}\n"));
            File.WriteAllText(path,text); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Editor.Focus(); Application.DoEvents();
            var editor = main.Editor; var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var highlight = typeof(MainWindow).GetMethod("HighlightVisible",flags)!;
            var coverage = typeof(MainWindow).GetField("highlighted",flags)!;
            foreach (bool upward in new[] { true,false })
            {
                int anchor = editor.GetFirstCharIndexFromLine(600) + 10;
                for (int step = 0; step < 5; step++)
                {
                    int active = editor.GetFirstCharIndexFromLine(upward ? 580 - step * 4 : 620 + step * 4) + 6;
                    // EM_SETSEL retains direction, unlike SelectionStart/Length.
                    // Mouse drag and Shift-extension both depend on this active end.
                    SendScrollTestMessage(editor.Handle,0xB1,anchor,active); editor.ScrollToCaret();
                    Check(GetSelectionTestCaret(out var before),"native caret is available");
                    int top = (int)SendScrollTestMessage(editor.Handle,0xCE,0,0);
                    coverage.SetValue(main,null); highlight.Invoke(main,null);
                    Check(GetSelectionTestCaret(out var after) && before == after,"syntax update preserves the active end of a reverse selection");
                    Check(editor.SelectionStart == Math.Min(anchor,active) && editor.SelectionStart + editor.SelectionLength == Math.Max(anchor,active),"syntax update preserves selection bounds");
                    Check((int)SendScrollTestMessage(editor.Handle,0xCE,0,0) == top,"highlighting does not move the viewport");
                }
            }
            Check(editor.GetDocumentText() == text && main.Current.Text == text && !main.Current.Dirty,"selection and highlighting never modify source text");
        });
        Run("editor syntax updates avoid native selection and text writes throughout a long selection",() =>
        {
            string path = Path.Combine(temp,"mouse-drag-scroll.geo"),settings = Path.Combine(temp,"mouse-drag-scroll.json");
            string text = string.Concat(Enumerable.Repeat("55.5;37.5;55.501;37.501;#12AB34;\n",12000));
            File.WriteAllText(path,text); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Editor.Focus(); Application.DoEvents();
            var editor = main.Editor; var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var highlight = typeof(MainWindow).GetMethod("HighlightVisible",flags)!;
            // Native mouse tracking has private state beyond sorted selection
            // bounds. Observe the actual messages that used to reset this state,
            // without moving the user's mouse or simulating global button input.
            SendScrollTestMessage(editor.Handle,0xB1,editor.GetFirstCharIndexFromLine(11000),editor.GetFirstCharIndexFromLine(10000)); editor.ScrollToCaret();
            using var spy = new SelectionWriteSpy(editor.Handle);
            foreach (int delta in new[] { -30,-30,60,30,-60 })
            {
                SendScrollTestMessage(editor.Handle,0xB6,0,delta);
                typeof(MainWindow).GetField("highlighted",flags)!.SetValue(main,null); highlight.Invoke(main,null);
                Check(spy.SelectionWrites == 0 && spy.TextWrites == 0,"colouring a new viewport never moves selection or replaces document text");
            }
            Check(editor.GetDocumentText() == text && !main.Current.Dirty,"syntax updates change only formatting");
        });
        Run("editor native character selection disables word snapping and preserves punctuation boundaries",() =>
        {
            string path = Path.Combine(temp,"character-selection.tfl"),settings = Path.Combine(temp,"character-selection.json");
            const string text = "STATIC;#EEEEEE;1;#123ABC;\n55;37;\n55.001;37;\n55;37.001;\n";
            File.WriteAllText(path,text); new Preferences(settings) { Autosave = false }.Save();
            using var main = new MainWindow(settings) { Opacity = 0,ShowInTaskbar = false }; main.Show(); main.OpenFile(path); main.Editor.Focus(); Application.DoEvents();
            var editor = main.Editor;
            for (int generation = 0; generation < 2; generation++)
            {
                typeof(MainWindow).GetField("highlighted",BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(main,null);
                typeof(MainWindow).GetMethod("HighlightVisible",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(main,null);
                editor.Select(text.IndexOf('#'),7); Check(editor.SelectionColor.ToArgb() == Color.FromArgb(238,238,238).ToArgb(),"range formatting works after handle creation and recreation");
                // The managed property already returned false before the fix,
                // while RichEdit's ECO_AUTOWORDSELECTION remained enabled.
                long options = SendScrollTestMessage(editor.Handle,0x44e /* EM_GETOPTIONS */,0,0).ToInt64();
                Check(!editor.AutoWordSelection && (options & 1) == 0,"native word snapping is disabled after load and handle recreation");
                Check((options & 0x1c0) == 0x1c0,"automatic scrolling and multiline Enter options remain enabled");
                foreach (int start in new[] { text.IndexOf('#'),text.LastIndexOf('#') })
                {
                    foreach (bool reverse in new[] { false,true })
                    {
                        SendScrollTestMessage(editor.Handle,0xB1 /* EM_SETSEL */,reverse ? start + 7 : start,reverse ? start : start + 7);
                        Check(editor.SelectionStart == start && editor.SelectionLength == 7 && editor.SelectedText == text.Substring(start,7),"native selection supports the hash without either semicolon");
                    }
                    editor.Select(start,1); Check(editor.SelectedText == "#","hash remains individually selectable");
                    editor.Select(start + 1,6); Check(editor.SelectedText == text.Substring(start + 1,6),"digits remain individually selectable");
                    editor.Select(start - 1,9); Check(editor.SelectedText == text.Substring(start - 1,9),"selection can still include delimiters when requested");
                }
                Check(main.Current.Text == text && !main.Current.Dirty,"selection leaves content and history unchanged");
                if (generation == 0) typeof(Control).GetMethod("RecreateHandle",BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor,null);
            }
        });
    }
}
