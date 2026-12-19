using System.Runtime.InteropServices;

namespace Hush.Windows;

internal static class KeyboardState
{
    internal const int Shift = 0x10, Control = 0x11, Alt = 0x12, LeftWin = 0x5B, RightWin = 0x5C;

    internal static bool IsDown(int virtualKey) => GetAsyncKeyState(virtualKey) < 0;

    internal static bool ModifiersDown() =>
        IsDown(Shift) || IsDown(Control) || IsDown(Alt) || IsDown(LeftWin) || IsDown(RightWin);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
}
