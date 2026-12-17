using System.Runtime.InteropServices;

namespace TmpSectorEditor;

// RichEdit uses one UTF-16 character per paragraph break, just like Document's LF
// text. WinForms' general CR/LF adjustment scans/copies text for selection queries.
public sealed class SectorTextBox : RichTextBox
{
    string emptyMessage = "";
    bool emptyCaretHidden;
    public string EmptyMessage => emptyMessage;
    [DllImport("user32.dll")] static extern bool HideCaret(nint window);
    [DllImport("user32.dll")] static extern bool ShowCaret(nint window);
    public void SetEmptyMessage(string message)
    {
        if (emptyMessage == message) return;
        emptyMessage = message;
        if (IsHandleCreated && Focused)
        {
            if (message.Length > 0 && !emptyCaretHidden) { HideCaret(Handle); emptyCaretHidden = true; }
            else if (message.Length == 0 && emptyCaretHidden) { ShowCaret(Handle); emptyCaretHidden = false; }
        }
        Invalidate();
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x8 /* WM_KILLFOCUS */) emptyCaretHidden = false;
        if (m.Msg == 0x7 /* WM_SETFOCUS */ && emptyMessage.Length > 0) { HideCaret(Handle); emptyCaretHidden = true; }
        if (emptyMessage.Length == 0 || m.Msg is not (0xF or 0x317 or 0x318)) return;
        // Draw the empty state over the native surface, including WM_PRINT used
        // by previews, without replacing text or hiding/recreating RichEdit.
        using var graphics = m.Msg == 0xF ? Graphics.FromHwnd(Handle) : Graphics.FromHdc(m.WParam);
        using var background = new SolidBrush(BackColor); graphics.FillRectangle(background, ClientRectangle);
        TextRenderer.DrawText(graphics, emptyMessage, Font, ClientRectangle, Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Range { public int Start, End; }
    [StructLayout(LayoutKind.Sequential)]
    struct TextRequest { public uint Bytes, Flags, CodePage; public nint DefaultCharacter, UsedDefault; }
    [StructLayout(LayoutKind.Sequential)]
    struct LengthRequest { public uint Flags, CodePage; }
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint wParam, ref Range range);
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint wParam, ref Point point);
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, ref Point point, nint lParam);
    [DllImport("user32.dll")] static extern unsafe nint SendMessage(nint window, int message, ref TextRequest request, char* buffer);
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, ref LengthRequest request, nint lParam);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // MainWindow owns document history, including map edits. Recording a
        // second native history just to clear it after every edit is expensive.
        SendMessage(Handle, 0x452 /* EM_SETUNDOLIMIT */, 0, 0);
        // RichEdit starts with ECO_AUTOWORDSELECTION set even when WinForms'
        // AutoWordSelection property is false. Clear the native default on each
        // handle creation so dragging can select e.g. #EEEEEE without its ';'.
        SendMessage(Handle, 0x44D /* EM_SETOPTIONS */, 3 /* ECOOP_AND */, -2 /* ~ECO_AUTOWORDSELECTION */);
    }
    public unsafe string GetDocumentText()
    {
        if (!IsHandleCreated) return base.Text.Replace("\r\n", "\n");
        char[] buffer = System.Buffers.ArrayPool<char>.Shared.Rent(TextLength + 1);
        try
        {
            var request = new TextRequest { Bytes = (uint)(buffer.Length * sizeof(char)), CodePage = 1200 };
            int length;
            fixed (char* pointer = buffer) length = (int)SendMessage(Handle, 0x45E /* EM_GETTEXTEX */, ref request, pointer);
            var span = buffer.AsSpan(0, length); span.Replace('\r', '\n');
            return new string(span);
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(buffer); }
    }
    Range Selection { get { var range = new Range(); SendMessage(Handle, 0x434, 0, ref range); return range; } }
    public new int TextLength
    {
        get
        {
            if (!IsHandleCreated) return base.TextLength;
            var request = new LengthRequest { Flags = 8 /* GTL_NUMCHARS, native paragraph breaks */, CodePage = 1200 };
            return (int)SendMessage(Handle, 0x45F /* EM_GETTEXTLENGTHEX */, ref request, 0);
        }
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public new int SelectionStart { get => Selection.Start; set => Select(value, SelectionLength); }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public new int SelectionLength { get { var r = Selection; return r.End - r.Start; } set => Select(SelectionStart, value); }
    public new void Select(int start, int length)
    {
        int count = TextLength; start = Math.Clamp(start, 0, count);
        var range = new Range { Start = start, End = start + Math.Clamp(length, 0, count - start) };
        SendMessage(Handle, 0x437, 0, ref range);
    }
    public new int GetFirstCharIndexFromLine(int line) => (int)SendMessage(Handle, 0xBB, line, 0);
    public new int GetLineFromCharIndex(int index) => (int)SendMessage(Handle, 0x436, 0, index);
    public new int GetCharIndexFromPosition(Point point) => Math.Clamp((int)SendMessage(Handle, 0xD7, 0, ref point), 0, TextLength);
    public new Point GetPositionFromCharIndex(int index)
    { var point = new Point(); SendMessage(Handle, 0xD6, ref point, index); return point; }
}
