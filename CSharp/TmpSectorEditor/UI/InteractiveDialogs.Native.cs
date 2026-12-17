using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace TmpSectorEditor;

internal static partial class NativeDialogs
{
    delegate bool WindowCallback(nint window,nint parameter);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread,uint message,nint wParam,nint lParam);
    [DllImport("user32.dll")] static extern bool PostMessage(nint window,uint message,nint wParam,nint lParam);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread,WindowCallback callback,nint parameter);
    sealed class PickerOwner : NativeWindow,IDisposable
    {
        public PickerOwner(nint owner,Rectangle bounds) => CreateHandle(new CreateParams { Caption = "TMP Sector Editor picker owner",Parent = owner,X = bounds.X,Y = bounds.Y,Width = bounds.Width,Height = bounds.Height,Style = unchecked((int)0x80000000) /* WS_POPUP */ });
        public void Dispose() => DestroyHandle();
    }
    // Shell/common dialogs run on their own STA with an invisible owned proxy.
    // Their native modal loop disables only that proxy, never the editor or an
    // existing parameter window. Return values retain the caller's lifetime.
    public static DialogResult Show(CommonDialog dialog,IWin32Window? owner)
    {
        nint ownerHandle = owner?.Handle ?? 0; uint caller = GetCurrentThreadId(),pickerThread = 0;
        var ownerControl = owner as Control;
        var ownerBounds = ownerControl?.RectangleToScreen(ownerControl.ClientRectangle) ?? Rectangle.Empty;
        DialogResult result = DialogResult.Cancel; ExceptionDispatchInfo? error = null;
        int completed = 0;
        var thread = new Thread(() =>
        {
            Volatile.Write(ref pickerThread,GetCurrentThreadId());
            try { using var proxy = new PickerOwner(ownerHandle,ownerBounds); result = dialog.ShowDialog(proxy); }
            catch (Exception exception) { error = ExceptionDispatchInfo.Capture(exception); }
            finally { Volatile.Write(ref completed,1); PostThreadMessage(caller,0,0,0); }
        }) { IsBackground = true,Name = "Sector editor file/colour picker" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        InteractiveDialogs.PumpUntil(() =>
        {
            if (Volatile.Read(ref completed) != 0) return true;
            if (ownerControl is { IsDisposed: true } && Volatile.Read(ref pickerThread) is > 0 and var id)
                EnumThreadWindows(id,(window,_) => { PostMessage(window,0x10 /* WM_CLOSE */,0,0); return true; },0);
            return false;
        });
        if (ownerControl is { IsDisposed: true }) return DialogResult.Cancel;
        error?.Throw(); return result;
    }
}
