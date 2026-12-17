using TmpSectorEditor.Core;

namespace TmpSectorEditor;

public sealed partial class MainWindow
{
    void EnableFileDrop(Control target)
    {
        target.AllowDrop = true;
        // Controls can be reparented when tool panes or tabs change.
        target.DragEnter -= FileDragOver; target.DragEnter += FileDragOver;
        target.DragOver -= FileDragOver; target.DragOver += FileDragOver;
        target.DragDrop -= FilesDropped; target.DragDrop += FilesDropped;
        target.ControlAdded -= FileDropControlAdded; target.ControlAdded += FileDropControlAdded;
        foreach (Control child in target.Controls) EnableFileDrop(child);
    }

    void FileDropControlAdded(object? sender, ControlEventArgs e)
    {
        if (e.Control != null) EnableFileDrop(e.Control);
    }

    static string[] DroppedFiles(IDataObject? data)
    {
        if (data?.GetDataPresent(DataFormats.FileDrop) != true || data.GetData(DataFormats.FileDrop) is not string[] paths) return [];
        return paths.Where(path => !string.IsNullOrWhiteSpace(path) && Formats.Extensions.Contains(Formats.Ext(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    void FileDragOver(object? sender, DragEventArgs e)
    {
        // Opening a document must never move or delete the source file.
        e.Effect = (e.AllowedEffect & DragDropEffects.Copy) != 0 && DroppedFiles(e.Data).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
    }

    void FilesDropped(object? sender, DragEventArgs e)
    {
        e.Effect = DragDropEffects.None;
        if ((e.AllowedEffect & DragDropEffects.Copy) == 0) return;
        string[] paths = DroppedFiles(e.Data).Where(File.Exists).ToArray();
        if (paths.Length == 0) return;
        // RichEdit must reject its native insertion of an OLE object/file path.
        // Open after the drag callback returns, including any unsaved-file dialog.
        if (sender is not RichTextBox) e.Effect = DragDropEffects.Copy;
        BeginInvoke((Action)(() =>
        {
            if (IsDisposed || Disposing) return;
            bool opened = false;
            foreach (string path in paths)
            {
                if (!OpenFile(path,Formats.Ext(path) == ".isc")) break;
                opened = true;
            }
            if (opened) Editor.Focus();
        }));
    }
}
