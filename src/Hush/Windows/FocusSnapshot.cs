using System;
using System.Runtime.InteropServices;

namespace Hush.Windows;

internal readonly record struct FocusSnapshot(nint Window, uint ProcessId, nint FocusedChild)
{
    public static FocusSnapshot Current()
    {
        nint window = GetForegroundWindow();
        if (window == 0)
            return default;
        uint threadId = GetWindowThreadProcessId(window, out uint processId);
        if (threadId == 0 || processId == Environment.ProcessId)
            return default;

        const uint InMoveSizeOrMenu = 0x02 | 0x04 | 0x08 | 0x10;
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(threadId, ref info) || info.Active != window || info.Focus == 0 ||
            (info.Flags & InMoveSizeOrMenu) != 0 || info.Capture != 0 || GetForegroundWindow() != window)
            return default;
        return new FocusSnapshot(window, processId, info.Focus);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
}
