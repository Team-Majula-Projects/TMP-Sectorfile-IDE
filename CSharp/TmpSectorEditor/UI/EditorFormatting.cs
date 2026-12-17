using System.Runtime.InteropServices;

namespace TmpSectorEditor;

internal static class EditorFormatting
{
    [DllImport("user32.dll",EntryPoint = "SendMessageW")]
    static extern nint SendMessage(nint window,int message,nint wParam,ref nint lParam);

    // Colour a detached TOM range, never the active selection. Selecting and
    // replacing an identical RTF fragment resets RichEdit's mouse-drag anchor
    // and reverses backwards selections even if their sorted bounds are restored.
    public static void Apply(SectorTextBox editor,int start,string text,Color[] foreground,Color[] background)
    {
        if (text.Length == 0) return;
        nint pointer = 0;
        SendMessage(editor.Handle,0x43C /* EM_GETOLEINTERFACE */,0,ref pointer);
        if (pointer == 0) throw new InvalidOperationException("RichEdit text object model is unavailable.");
        TextDocument document;
        try { document = (TextDocument)Marshal.GetObjectForIUnknown(pointer); }
        finally { Marshal.Release(pointer); }
        TextRange? range = null; TextFont? font = null; bool frozen = false;
        try
        {
            // Freeze batches layout/painting across all runs. Work remains
            // limited to the newly exposed viewport, including while dragging.
            document.Freeze(out _); frozen = true;
            document.Range(start,start + text.Length,out range); range.GetFont(out font);
            for (int i = 0; i < text.Length;)
            {
                int end = i + 1;
                while (end < text.Length && foreground[end] == foreground[i] && background[end] == background[i]) end++;
                range.SetRange(start + i,start + end);
                font.SetForeColor(ColorTranslator.ToWin32(foreground[i]));
                font.SetBackColor(ColorTranslator.ToWin32(background[i]));
                i = end;
            }
        }
        finally
        {
            try { if (frozen) document.Unfreeze(out _); }
            finally
            {
                if (font != null) Marshal.ReleaseComObject(font);
                if (range != null) Marshal.ReleaseComObject(range);
                Marshal.ReleaseComObject(document);
            }
        }
    }

    // Prefixes of the Windows SDK tom.h dual interfaces. Unused members keep
    // their ABI slots; only Freeze/Unfreeze, Range, GetFont, SetRange and colours
    // are invoked. No text-writing or selection methods are used here.
    [ComImport,Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D"),InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface TextDocument
    {
        void GetName(); void GetSelection(); void GetStoryCount(); void GetStoryRanges();
        void GetSaved(); void SetSaved(); void GetDefaultTabStop(); void SetDefaultTabStop();
        void New(); void Open(); void Save();
        void Freeze(out int count); void Unfreeze(out int count);
        void BeginEditCollection(); void EndEditCollection(); void Undo(); void Redo();
        void Range(int start,int end,out TextRange range);
    }
    [ComImport,Guid("8CC497C2-A1DF-11CE-8098-00AA0047BE5D"),InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface TextRange
    {
        void GetText(); void SetText(); void GetChar(); void SetChar(); void GetDuplicate();
        void GetFormattedText(); void SetFormattedText(); void GetStart(); void SetStart(); void GetEnd(); void SetEnd();
        void GetFont(out TextFont font);
        void SetFont(); void GetPara(); void SetPara(); void GetStoryLength(); void GetStoryType();
        void Collapse(); void Expand(); void GetIndex(); void SetIndex();
        void SetRange(int start,int end);
    }
    [ComImport,Guid("8CC497C3-A1DF-11CE-8098-00AA0047BE5D"),InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface TextFont
    {
        void GetDuplicate(); void SetDuplicate(); void CanChange(); void IsEqual(); void Reset();
        void GetStyle(); void SetStyle(); void GetAllCaps(); void SetAllCaps(); void GetAnimation(); void SetAnimation();
        void GetBackColor(); void SetBackColor(int color);
        void GetBold(); void SetBold(); void GetEmboss(); void SetEmboss();
        void GetForeColor(); void SetForeColor(int color);
    }
}
