using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Hush.Windows;

internal sealed class WindowsAppearance : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private readonly Dispatcher _dispatcher;
    private readonly bool _subscribed;
    private int _refreshPending;
    private volatile bool _disposed;

    public bool IsDark { get; private set; }
    public event Action? Changed;

    public WindowsAppearance(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        IsDark = ReadDarkMode();
        try
        {
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            _subscribed = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException)
        {
            Trace.TraceWarning("Windows theme notifications unavailable ({0}).", ex.GetType().Name);
        }
    }

    private void OnPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // Windows can send several notifications for a single theme change.
        if (_disposed || _dispatcher.HasShutdownStarted || Interlocked.Exchange(ref _refreshPending, 1) != 0)
            return;

        _dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref _refreshPending, 0);
            Refresh();
        }, DispatcherPriority.Background);
    }

    public void Refresh()
    {
        _dispatcher.VerifyAccess();
        if (_disposed)
            return;

        bool dark = ReadDarkMode();
        if (dark == IsDark)
            return;

        IsDark = dark;
        Changed?.Invoke();
    }

    private static bool ReadDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            Trace.TraceWarning("Cannot read Windows app theme ({0}). Using light mode.", ex.GetType().Name);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_subscribed)
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
    }
}
