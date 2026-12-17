using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    CompletionContext? completionContext;
    string? completionText, acceptedCompletionText;
    string? completionRequestText;
    int completionRequestCaret;
    int completionCaret, acceptedCompletionCaret;
    CompletionFile[] completionFiles = [];
    string[] completionBases = [];
    CancellationTokenSource? completionIndexCancellation;
    string? sectionDeclarationsText;
    List<IscSectionHeader> sectionDeclarations = [];
    readonly Dictionary<string,int> occupiedSections = new(StringComparer.OrdinalIgnoreCase);
    int sectionUsageStart = -1;

    void RefreshSectionUsage(string text,int editingHeader)
    {
        bool changed = !ReferenceEquals(sectionDeclarationsText,text);
        if (!changed && sectionUsageStart == editingHeader) return;
        if (changed) { sectionDeclarations = IscSections.Headers(text); sectionDeclarationsText = text; }
        sectionUsageStart = editingHeader; occupiedSections.Clear();
        foreach (var header in sectionDeclarations)
            if (header.Offset != editingHeader) occupiedSections.TryAdd(header.Name,header.Line);
    }
    bool SectionUnavailable(string header) => occupiedSections.ContainsKey(header.Trim('[',']'));
    string SectionUsageNotice(string header) => occupiedSections.TryGetValue(header.Trim('[',']'),out int line) ? string.Format(L.T("Already installed on line {0}."),line) : "";

    void RefreshFileCompletionIndex(bool force = true)
    {
        if (!Formats.SupportsFileReferences(Current.Path))
        {
            completionIndexCancellation?.Cancel(); completionIndexCancellation = null;
            completionFiles = []; completionBases = []; return;
        }
        var bases = new[] { Path.GetDirectoryName(Current.Path),Project.Folder }.Concat(Project.Directories)
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (!force && bases.SequenceEqual(completionBases,StringComparer.OrdinalIgnoreCase)) return;
        completionIndexCancellation?.Cancel(); completionIndexCancellation = null; completionFiles = []; completionBases = bases;
        if (bases.Length == 0) return;
        var paths = treeFilePaths.Concat(Project.Documents.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var source = new CancellationTokenSource(); completionIndexCancellation = source;
        _ = BuildFileCompletionIndexAsync(bases,paths,source);
    }
    async Task BuildFileCompletionIndexAsync(string[] bases, string[] paths, CancellationTokenSource source)
    {
        CompletionFile[]? index = null;
        try { index = await Task.Run(() => EditorCompletion.IndexFiles(bases,paths,source.Token)).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        if (IsDisposed || Disposing) { source.Dispose(); return; }
        try
        {
            BeginInvoke((Action)(() =>
            {
                try
                {
                    if (completionIndexCancellation != source) return;
                    completionIndexCancellation = null;
                    if (source.IsCancellationRequested || index == null) return;
                    completionFiles = index;
                    RefreshRequestedCompletion();
                }
                finally { source.Dispose(); }
            }));
        }
        catch (InvalidOperationException) { source.Dispose(); }
    }
    void RequestEditorCompletion()
    {
        completionRequestText = Current.Text; completionRequestCaret = Editor.SelectionStart;
        UpdateColorCompletion();
    }
    void RefreshRequestedCompletion()
    {
        if (Editor.Focused && (colorCompletion.Visible || ReferenceEquals(completionRequestText,Current.Text) && completionRequestCaret == Editor.SelectionStart)) UpdateColorCompletion();
    }
    void DismissEditorCompletion() { completionRequestText = null; colorCompletion.Hide(); }
    void UpdateColorCompletion()
    {
        if (loading || highlighting || Editor.SelectionLength > 0) { colorCompletion.Hide(); return; }
        int caret = Editor.SelectionStart; string text = Current.Text;
        if (ReferenceEquals(text,acceptedCompletionText) && caret == acceptedCompletionCaret) { colorCompletion.Hide(); return; }
        var context = EditorCompletion.Context(Current.Path,text,caret,Project.References);
        if (context == null) { colorCompletion.Hide(); return; }
        string[] values;
        if (context.Kind == CompletionKind.Colour)
        {
            if (context.Prefix.Length == 0) Project.RefreshSymbols();
            values = Project.Colors.Keys.Where(k => k.StartsWith(context.Prefix,StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).Select(k => "<" + k + ">").ToArray();
        }
        else if (context.Kind == CompletionKind.Section) { RefreshSectionUsage(text,context.Start); values = IscSections.Values(context.Prefix); }
        else if (context.Kind == CompletionKind.File) values = EditorCompletion.FileValues(completionFiles,context.Prefix);
        else values = EditorCompletion.PointValues(Project.References,context.Prefix);
        if (values.Length == 0) { colorCompletion.Hide(); return; }
        colorCompletion.DrawMode = context.Kind == CompletionKind.Section ? DrawMode.OwnerDrawFixed : DrawMode.Normal;
        colorCompletion.ItemHeight = context.Kind == CompletionKind.Section ? colorCompletion.Font.Height * 2 + 8 : colorCompletion.Font.Height + 2;
        string? previous = colorCompletion.Visible && completionContext?.Start == context.Start ? colorCompletion.SelectedItem as string : null;
        colorCompletion.BeginUpdate(); colorCompletion.Items.Clear(); colorCompletion.Items.AddRange(values); colorCompletion.EndUpdate();
        int selected = Array.IndexOf(values,previous);
        if (context.Kind == CompletionKind.Section)
        { if (selected < 0 || SectionUnavailable(values[selected])) selected = Array.FindIndex(values,value => !SectionUnavailable(value)); }
        else selected = Math.Max(0,selected);
        colorCompletion.SelectedIndex = selected; colorCompletionStart = context.Start;
        completionContext = context; completionText = text; completionCaret = caret;
        colorCompletion.AccessibleName = context.Kind == CompletionKind.Section ? L.T("ISC sections") : context.Kind == CompletionKind.File ? L.T("File references") : context.Kind == CompletionKind.Point ? L.T("Known points") : L.T("Colours");
        var point = Editor.GetPositionFromCharIndex(caret); point.Offset(Editor.Left,Editor.Top + Editor.Font.Height);
        int width = Math.Min(Editor.Parent!.ClientSize.Width,(int)((context.Kind == CompletionKind.Section ? 520 : 420) * DeviceDpi / 96f));
        int height = Math.Min(Editor.Parent.ClientSize.Height,colorCompletion.ItemHeight * Math.Min(8,values.Length) + 4);
        point.X = Math.Clamp(point.X,0,Math.Max(0,Editor.Parent.ClientSize.Width - width));
        if (point.Y + height > Editor.Parent.ClientSize.Height) point.Y -= height + Editor.Font.Height;
        colorCompletion.Bounds = new Rectangle(point.X,Math.Max(0,point.Y),width,height);
        colorCompletion.HorizontalScrollbar = true;
        ClearEditorHint(); colorCompletion.Show(); colorCompletion.BringToFront();
    }
    void DrawSectionCompletion(object? sender,DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= colorCompletion.Items.Count) return;
        string header = (string)colorCompletion.Items[e.Index]; var section = IscSections.Find(header);
        bool unavailable = SectionUnavailable(header);
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var background = new SolidBrush(selected ? Theme.Selected : colorCompletion.BackColor);
        e.Graphics.FillRectangle(background,e.Bounds);
        var title = new Rectangle(e.Bounds.X + 6,e.Bounds.Y + 2,e.Bounds.Width - 12,colorCompletion.Font.Height + 2);
        var description = new Rectangle(title.X,title.Bottom,e.Bounds.Width - 12,colorCompletion.Font.Height + 2);
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(e.Graphics,unavailable ? header + " — " + L.T("Already installed") : header,colorCompletion.Font,title,unavailable ? Color.Gold : Theme.Text,flags);
        TextRenderer.DrawText(e.Graphics,unavailable ? SectionUsageNotice(header) : L.T(section?.Description ?? ""),colorCompletion.Font,description,unavailable ? Color.Gold : selected ? Theme.Text : Theme.Muted,flags);
        e.DrawFocusRectangle();
    }
    void SectionCompletionHint(object? sender,MouseEventArgs e)
    {
        int index = colorCompletion.IndexFromPoint(e.Location);
        string value = completionContext?.Kind == CompletionKind.Section && index >= 0 && IscSections.Find((string)colorCompletion.Items[index]) is {} section ? section.Header + "\n" + (SectionUnavailable(section.Header) ? SectionUsageNotice(section.Header) + "\n" : "") + L.T(section.Description) : "";
        if (tooltips.GetToolTip(colorCompletion) != value) tooltips.SetToolTip(colorCompletion,value);
    }
    void AcceptColorCompletion()
    {
        if (!ReferenceEquals(completionText,Current.Text) || completionCaret != Editor.SelectionStart) UpdateColorCompletion();
        if (!colorCompletion.Visible || colorCompletion.SelectedItem is not string value || completionContext is not {} context) return;
        if (context.Kind == CompletionKind.Section)
        {
            RefreshSectionUsage(Current.Text,context.Start);
            if (SectionUnavailable(value)) { Editor.Focus(); return; }
        }
        colorCompletion.Hide();
        // Completion is a separate undo step, even when it follows fast typing.
        lastTyping = DateTime.MinValue; Editor.Select(context.Start,context.End - context.Start); Editor.SelectedText = value; lastTyping = DateTime.MinValue;
        acceptedCompletionText = Current.Text; acceptedCompletionCaret = Editor.SelectionStart;
        Editor.Focus();
        if (context.Kind == CompletionKind.File && (value.EndsWith('/') || value.EndsWith('\\')))
        {
            acceptedCompletionText = null; UpdateColorCompletion();
        }
    }
    bool ColorCompletionKey(Keys key)
    {
        if (!colorCompletion.Visible && key == Keys.Tab && Editor.Focused) UpdateColorCompletion();
        if (!colorCompletion.Visible) return false;
        if (key is Keys.Enter or Keys.Tab) { AcceptColorCompletion(); return true; }
        if (key == Keys.Escape)
        {
            acceptedCompletionText = Current.Text; acceptedCompletionCaret = Editor.SelectionStart; DismissEditorCompletion(); return true;
        }
        if (key is Keys.Up or Keys.Down)
        {
            int step = key == Keys.Up ? -1 : 1;
            int index = colorCompletion.SelectedIndex < 0 ? step > 0 ? 0 : colorCompletion.Items.Count - 1 : colorCompletion.SelectedIndex + step;
            for (; index >= 0 && index < colorCompletion.Items.Count; index += step)
                if (completionContext?.Kind != CompletionKind.Section || !SectionUnavailable((string)colorCompletion.Items[index])) { colorCompletion.SelectedIndex = index; break; }
            return true;
        }
        return false;
    }
}
