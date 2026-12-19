using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Hush.Windows;

internal sealed class GlobalShortcut : IDisposable
{
    private const int WmHotKey = 0x0312;
    private const uint Alt = 1, Control = 2, Shift = 4, NoRepeat = 0x4000;
    private const int AlreadyRegistered = 1409;
    private static readonly (string Name, uint Modifiers, uint Key)[] Bindings =
    [
        ("Ctrl+Alt+Space", Control | Alt, ' '),
        ("Ctrl+Shift+Space", Control | Shift, ' '),
        ("Alt+Shift+D", Alt | Shift, 'D'),
        ("Ctrl+Alt+D", Control | Alt, 'D')
    ];

    public static IReadOnlyList<string> Gestures { get; } =
        Array.AsReadOnly(Array.ConvertAll(Bindings, binding => binding.Name));

    private readonly HwndSource _source;
    private readonly DispatcherTimer _releaseCheck;
    private readonly Func<int, bool> _isKeyDown;
    private int _activeId;
    private bool _disposed;

    public event Action? Pressed;
    public event Action? Released;

    public GlobalShortcut(Window window, Func<int, bool>? isKeyDown = null)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle())
            ?? throw new InvalidOperationException("The shortcut needs a window handle.");
        _isKeyDown = isKeyDown ?? KeyboardState.IsDown;
        // WM_HOTKEY has no key-up counterpart. Check just the active chord during a hold.
        _releaseCheck = new DispatcherTimer(DispatcherPriority.Input, _source.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(15)
        };
        _releaseCheck.Tick += CheckRelease;
        _source.AddHook(HandleMessage);
    }

    public bool TrySet(string gesture, out string error)
    {
        _source.Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed || _source.IsDisposed, this);
        int index = Array.FindIndex(Bindings, binding => binding.Name == gesture);
        if (index < 0)
        {
            error = "Choose a shortcut from the list.";
            return false;
        }

        error = string.Empty;
        int id = index + 1;
        if (_activeId == id)
            return true;

        // Reserve the new combination first so a conflict leaves the old one working.
        var binding = Bindings[index];
        if (!RegisterHotKey(_source.Handle, id, binding.Modifiers | NoRepeat, binding.Key))
        {
            int code = Marshal.GetLastWin32Error();
            error = code == AlreadyRegistered
                ? $"{gesture} is already in use. Choose a different shortcut."
                : $"Windows couldn't register {gesture}. {new Win32Exception(code).Message}";
            return false;
        }

        if (_activeId != 0 && !UnregisterHotKey(_source.Handle, _activeId))
        {
            error = $"Windows couldn't release the previous shortcut. {new Win32Exception().Message}";
            UnregisterHotKey(_source.Handle, id);
            return false;
        }

        EndHold();
        _activeId = id;
        return true;
    }

    private nint HandleMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmHotKey && _activeId != 0 && wParam == _activeId)
        {
            handled = true;
            if (!_releaseCheck.IsEnabled && IsHeld(_activeId - 1, _isKeyDown))
            {
                _releaseCheck.Start();
                Pressed?.Invoke();
            }
        }

        return 0;
    }

    internal static bool IsHeld(int bindingIndex, Func<int, bool> isDown)
    {
        var binding = Bindings[bindingIndex];
        return isDown((int)binding.Key)
            && ((binding.Modifiers & Control) == 0 || isDown(KeyboardState.Control))
            && ((binding.Modifiers & Alt) == 0 || isDown(KeyboardState.Alt))
            && ((binding.Modifiers & Shift) == 0 || isDown(KeyboardState.Shift));
    }

    private void CheckRelease(object? sender, EventArgs e)
    {
        if (!_disposed && !IsHeld(_activeId - 1, _isKeyDown))
            EndHold();
    }

    private void EndHold()
    {
        if (!_releaseCheck.IsEnabled)
            return;
        _releaseCheck.Stop();
        Released?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _releaseCheck.Stop();
        _releaseCheck.Tick -= CheckRelease;
        if (!_source.IsDisposed)
        {
            _source.RemoveHook(HandleMessage);
            if (_activeId != 0)
                UnregisterHotKey(_source.Handle, _activeId);
        }
        _activeId = 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
}
