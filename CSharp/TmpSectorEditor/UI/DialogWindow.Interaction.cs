using System.Runtime.InteropServices;

namespace TmpSectorEditor;

public sealed partial class DialogWindow
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool BlockEditor { get; init; }

    // Keep synchronous return values and scoped preview/timer lifetimes, but
    // show an owned modeless form. A normal ShowDialog disables every window
    // on this UI thread. This local message loop dispatches input to all of
    // them without ever changing another window's Enabled state.
    public new DialogResult ShowDialog(IWin32Window? owner)
    {
        if (BlockEditor) return base.ShowDialog(owner);
        Show(owner);
        InteractiveDialogs.PumpUntil(() => IsDisposed || !Visible);
        return DialogResult == DialogResult.None ? DialogResult.Cancel : DialogResult;
    }
    public new DialogResult ShowDialog() => ShowDialog(null);
}

internal static class InteractiveDialogs
{
    [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjectsEx(uint count,nint handles,uint milliseconds,uint wakeMask,uint flags);
    public static void PumpUntil(Func<bool> complete)
    {
        while (!complete())
        {
            Application.DoEvents();
            if (!complete()) MsgWaitForMultipleObjectsEx(0,0,50,0x4ff /* QS_ALLINPUT */,4 /* MWMO_INPUTAVAILABLE */);
        }
    }
}
