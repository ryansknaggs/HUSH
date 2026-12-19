using System;
using System.Threading;
using System.Windows;

namespace Hush;

public partial class App : Application
{
    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool startup = Array.Exists(e.Args, arg => arg == "--startup");
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\Hush.Dictation.Show.5c3fe5c4", out bool first);
        if (!first)
        {
            if (!startup)
                _showSignal.Set();
            Shutdown();
            return;
        }

        var window = new MainWindow();
        window.LoadProfile();
        MainWindow = window;
        _listener = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) =>
            Dispatcher.InvokeAsync(window.Restore), null, Timeout.Infinite, false);
        if (startup)
            window.StartInBar();
        else
            window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _listener?.Unregister(null);
        _showSignal?.Dispose();
        base.OnExit(e);
    }
}
