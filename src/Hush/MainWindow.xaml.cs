using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Hush.Audio;
using Hush.AI;
using InputDevice = Hush.Audio.InputDevice;
using Hush.Dictation;
using Hush.Storage;
using Hush.Views;
using Hush.Windows;
using Forms = System.Windows.Forms;

namespace Hush;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Transcript> _history = [];
    private readonly ProfileStore _store = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hush", "Dictation"));
    private readonly DispatcherTimer _meter = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DictationSession _session;
    private readonly DictationDock _dock;
    private readonly WindowsAppearance _windowsAppearance;
    private Preferences _options = new();
    private GlobalShortcut? _shortcut;
    private Forms.NotifyIcon? _tray;
    private bool _changing, _readOnly, _quitting, _devicesLoading;
    private bool _shortcutAvailable;

    public MainWindow()
    {
        _windowsAppearance = new WindowsAppearance(Dispatcher);
        Activated += (_, _) => _windowsAppearance.Refresh();
        _windowsAppearance.Changed += () =>
        {
            if (_options.Appearance == AppearanceMode.System)
                ApplyAppearance();
        };
        ApplyAppearance();
        InitializeComponent();
        _session = new DictationSession(Dispatcher, () => new Microphone());
        _dock = new DictationDock();
        _meter.Tick += (_, _) =>
        {
            var elapsed = _session.Elapsed;
            RecordTitle.Text = $"Listening   {elapsed:mm\\:ss}";
            float level = _session.Level;
            _dock.Pulse(level, elapsed);
            if (IsVisible && WindowState != WindowState.Minimized)
                Wave.Pulse(level, elapsed.TotalSeconds);
        };
        _session.StateChanged += UpdateState;
        _session.Notice += ShowNotice;
        _session.Completed += item =>
        {
            _history.Insert(0, item);
            if (_history.Count > Transcript.Capacity)
                _history.RemoveAt(_history.Count - 1);
            HistoryChanged();
            Log.ScrollToHome();
        };
        _dock.RecordRequested += async () => await _session.ToggleDockAsync(_options);
        _dock.CancelRequested += _session.Cancel;
        _dock.RestoreRequested += Restore;
        _dock.ViewRequested += ShowDock;
        _dock.PositionChanged += SavePosition;
        Settings.Quit.Click += (_, _) => Quit();
        Settings.Requested += SetOptions;
        Providers.Requested += SetProviders;
        Settings.EdgeChanged += edge => SavePosition(_options.Dock with { Edge = edge, Offset = .5 });
        Dictionary.Changed += terms =>
        {
            _options = _options with { Dictionary = terms };
            Dictionary.Display(terms);
            Settings.Display(_options);
            SaveProfile();
        };
        HistoryList.ItemsSource = _history;
        Home.IsChecked = true;
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && !_quitting)
                ShowDock(DockView.Bar);
            bool maximized = WindowState == WindowState.Maximized;
            MaxButton.Content = maximized ? "\uE923" : "\uE922";
            Shell.Margin = maximized ? new Thickness(7) : new Thickness(0);
        };
    }

    private void ApplyAppearance() => AccentTheme.Apply(Application.Current.Resources, _options.AccentColor,
        AccentTheme.IsDark(_options.Appearance, _windowsAppearance.IsDark));

    // Resolve the stored appearance before the first frame, even if it overrides Windows.
    internal void LoadProfile()
    {
        try
        {
            var profile = _store.Load();
            _options = profile.Preferences;
            ApplyAppearance();
            foreach (var entry in profile.History)
                _history.Add(entry);
        }
        catch (Exception ex)
        {
            _readOnly = true;
            ShowWarning("Hush couldn’t open your profile. Changes will stay in this session to protect the original file.", ex);
        }
    }

    internal void StartInBar() => InitializeSession(true);

    private void OnLoaded(object sender, RoutedEventArgs e) => InitializeSession(false);

    private async void InitializeSession(bool startInBar)
    {
        Loaded -= OnLoaded;
        _shortcut = new GlobalShortcut(this);
        _shortcut.Pressed += () =>
        {
            if (_session.State == SessionState.Ready)
                Message.Visibility = Visibility.Collapsed;
            _session.BeginShortcut(_options);
        };
        _shortcut.Released += async () => await _session.EndShortcutAsync();
        _shortcutAvailable = _shortcut.TrySet(_options.Shortcut, out var error);
        if (!_shortcutAvailable)
            ShowWarning(error);

        CreateTrayIcon();
        _dock.SetPosition(_options.Dock);
        ShowHistory();
        Settings.Display(_options);
        Providers.Display(_options.Ai);
        Dictionary.Display(_options.Dictionary);
        _changing = true;
        LanguageMode.SelectedIndex = _options.Multilingual ? 1 : 0;
        _changing = false;
        DisplayDevices([]);
        if (startInBar)
            ShowDock(DockView.Bar);
        _ = LoadDevicesAsync();
        await _session.LoadAsync(_options.Multilingual, _options.Ai.UsesSpeechApi);
    }

    private void CreateTrayIcon()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Hush", null, (_, _) => Restore());
        menu.Items.Add("Mini bar", null, (_, _) => ShowDock(DockView.Bar));
        menu.Items.Add("Compact dock", null, (_, _) => ShowDock(DockView.Compact));
        menu.Items.Add("Dictation panel", null, (_, _) => ShowDock(DockView.Panel));
        menu.Items.Add("Hide dock", null, (_, _) => _dock.SetView(DockView.Transient));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit Hush", null, (_, _) => Quit());
        _tray = new Forms.NotifyIcon
        {
            Text = "Hush",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Restore(); };
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        Dashboard.Visibility = sender == Home ? Visibility.Visible : Visibility.Collapsed;
        Dictionary.Visibility = sender == Words ? Visibility.Visible : Visibility.Collapsed;
        Settings.Visibility = sender == Options ? Visibility.Visible : Visibility.Collapsed;
        Providers.Visibility = sender == AiTab ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = ((RadioButton)sender).Content.ToString();
    }

    private void UpdateState()
    {
        var state = _session.State;
        bool recording = state == SessionState.Recording;
        var ai = _options.Ai;
        bool busy = recording || state is SessionState.Transcribing or SessionState.Correcting;
        bool offline = !ai.UsesSpeechApi && !ai.UsesTextApi;
        PrivacyIcon.Text = offline ? "\uE72E" : "\uE753";
        PrivacyText.Text = offline ? "On-device only" :
            $"Audio · {ai.Speech.Label()}    Text · {ai.Cleanup.Label()}";
        Privacy.ToolTip = offline ? "Speech and text stay on this PC." : "Change where you send dictation in AI providers.";
        if (_tray != null)
            _tray.Text = $"Hush — {PrivacyText.Text}";
        Providers.IsEnabled = !busy && state != SessionState.Loading;
        if (busy)
            Home.IsChecked = true;
        Navigation.IsEnabled = !busy;
        Log.IsEnabled = Clear.IsEnabled = !busy;
        Inputs.IsEnabled = !busy && state != SessionState.Loading;
        Record.IsEnabled = state is SessionState.Ready or SessionState.Recording or SessionState.Unavailable;
        RecordIcon.Text = recording ? "\uE71A" : "\uE720";
        Cancel.Visibility = recording || state == SessionState.Correcting ||
            (ai.UsesSpeechApi && state == SessionState.Transcribing) ? Visibility.Visible : Visibility.Collapsed;
        ModelName.Text = ai.UsesSpeechApi ? ai.Speech.Label() : _options.Multilingual ? "Parakeet v3" : "Parakeet v2";
        MultiLabel.Content = ai.UsesSpeechApi ? "Multilingual" : "Multilingual (25)";
        LanguageMode.ToolTip = ai.UsesSpeechApi ? "API language detection is automatic. This setting controls English filler removal." : null;
        ModelStatus.Text = state switch
        {
            SessionState.Unavailable => "Model unavailable",
            SessionState.Loading => "Loading model…",
            _ when ai.UsesSpeechApi => "Speech API",
            _ => _options.Multilingual ? "25 languages" : "English"
        };
        ReadyDot.Fill = state switch
        {
            SessionState.Unavailable => Brushes.IndianRed,
            SessionState.Loading => Brushes.DarkGray,
            _ => Brushes.MediumSeaGreen
        };
        var (title, instruction, label) = state switch
        {
            SessionState.Loading => ("Getting ready", "Loading the speech model on this PC.", "Loading…"),
            SessionState.Unavailable => ("Model unavailable", "Check the files or try another language.", "Retry"),
            SessionState.Recording => ("Listening   00:00", _session.IsShortcutRecording
                ? "Release the shortcut to finish." : "Click Stop when you’re done speaking.", "Stop dictation"),
            SessionState.Transcribing => ("Transcribing…", ai.UsesSpeechApi ? $"Sending audio to {ai.Speech.Label()}." : "Turning your speech into text on this PC.", "Working…"),
            SessionState.Correcting => ("Correcting…", $"Sending text to {ai.Cleanup.Label()}.", "Working…"),
            _ => ("Ready to dictate", !_shortcutAvailable ? "Set an available shortcut in Settings." :
                _options.AutoType ? "Hold the shortcut to type in another app." : "Hold the shortcut to dictate here.", "Start dictation")
        };
        RecordTitle.Text = title;
        Instructions.Text = instruction;
        RecordLabel.Text = label;
        UpdateKeys();
        _dock.SetSession(state, _session.IsShortcutRecording, _shortcutAvailable ? _options.Shortcut : null, ai);
        if (recording)
        {
            Wave.Pulse(0, 0);
            _meter.Start();
        }
        else
        {
            _meter.Stop();
            Wave.Reset();
        }
    }

    private void UpdateKeys()
    {
        Keys.Children.Clear();
        if (_session.State != SessionState.Ready || !_shortcutAvailable)
            return;
        foreach (var key in _options.Shortcut.Split('+'))
        {
            if (Keys.Children.Count > 0)
                Keys.Children.Add(new TextBlock { Text = "+", Foreground = Brushes.White, Opacity = .75,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 1) });
            Keys.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromArgb(104, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(19, 255, 255, 255)),
                CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 3, 7, 4),
                Child = new TextBlock { Text = key, Foreground = Brushes.White, FontSize = 12 }
            });
        }
    }

    private void SetOptions(Preferences options)
    {
        if (_shortcut != null && !_shortcut.TrySet(options.Shortcut, out var error))
        {
            ShowWarning(error);
            options = options with { Shortcut = _options.Shortcut };
        }
        else
            _shortcutAvailable = true;
        bool refreshAppearance = options.AccentColor != _options.AccentColor || options.Appearance != _options.Appearance;
        _options = options;
        if (refreshAppearance)
            ApplyAppearance();
        Settings.Display(_options);
        SaveProfile();
        UpdateState();
    }

    private bool SetProviders(AiOptions ai)
    {
        if (_session.State is not (SessionState.Ready or SessionState.Unavailable))
            return false;
        var next = _options with { Ai = ai };
        if (!SaveProfile(next))
            return false;
        bool reload = ai.UsesSpeechApi != _options.Ai.UsesSpeechApi || _session.State == SessionState.Unavailable;
        _options = next;
        Settings.Display(_options);
        Message.Visibility = Visibility.Collapsed;
        if (reload)
            _ = _session.LoadAsync(_options.Multilingual, ai.UsesSpeechApi);
        else
            UpdateState();
        return true;
    }

    private async void ChangeLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (_changing || _shortcut == null || LanguageMode.SelectedIndex < 0)
            return;
        _options = _options with { Multilingual = LanguageMode.SelectedIndex == 1 };
        Settings.Display(_options);
        SaveProfile();
        Message.Visibility = Visibility.Collapsed;
        if (!_options.Ai.UsesSpeechApi)
            await _session.LoadAsync(_options.Multilingual);
    }

    private void ChangeMicrophone(object sender, SelectionChangedEventArgs e)
    {
        if (!_changing && Microphones.SelectedItem is InputDevice device)
        {
            _options = _options with { DeviceId = device.Id };
            Settings.Display(_options);
            SaveProfile();
        }
    }

    private async void RefreshDevices(object sender, EventArgs e) => await LoadDevicesAsync();

    private async System.Threading.Tasks.Task LoadDevicesAsync()
    {
        if (_devicesLoading)
            return;
        _devicesLoading = true;
        try { DisplayDevices(await System.Threading.Tasks.Task.Run(Microphone.ListDevices)); }
        catch (Exception ex) { ShowWarning("Couldn’t list microphones. Check your Windows audio devices.", ex); }
        finally { _devicesLoading = false; }
    }

    private void DisplayDevices(System.Collections.Generic.IReadOnlyList<InputDevice> inputs)
    {
        var devices = inputs.Prepend(new InputDevice("", "System default microphone")).ToList();
        if (!devices.Any(d => d.Id == _options.DeviceId))
            devices.Add(new InputDevice(_options.DeviceId, "Selected microphone unavailable"));
        _changing = true;
        Microphones.ItemsSource = devices;
        Microphones.SelectedValue = _options.DeviceId;
        _changing = false;
    }

    private bool SaveProfile(Preferences? next = null)
    {
        if (_readOnly)
        {
            ShowWarning("Profile unavailable. Changes are limited to this session.");
            return false;
        }
        try { _store.Save(next ?? _options, _history.ToArray()); return true; }
        catch (Exception ex)
        {
            ShowWarning("Couldn’t update your saved profile. The previous copy remains on disk.", ex);
            return false;
        }
    }

    private void SavePosition(DockPosition position)
    {
        if (!position.IsValid() || position == _options.Dock)
            return;
        _options = _options with { Dock = position };
        _dock.SetPosition(position);
        Settings.Display(_options);
        SaveProfile();
    }

    private void ShowHistory()
    {
        Empty.Visibility = _history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility = Log.Visibility = _history.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HistoryChanged()
    {
        ShowHistory();
        if (_options.RememberHistory)
            SaveProfile();
    }

    private void CopyEntry(object sender, RoutedEventArgs e)
    {
        var item = (Transcript)((Button)sender).DataContext;
        CopyText(item.Text, "Copied");
    }

    private void CopyOriginal(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is Transcript { OriginalText: string original })
            CopyText(original, "Original copied");
    }

    private void CopyText(string text, string confirmation)
    {
        try
        {
            Clipboard.SetText(text);
            _dock.Notify(confirmation);
        }
        catch (ExternalException ex) { ShowWarning("The clipboard is busy. Try copying again.", ex); }
    }

    private void DeleteEntry(object sender, RoutedEventArgs e)
    {
        _history.Remove((Transcript)((Button)sender).DataContext);
        HistoryChanged();
    }

    private void ClearHistory(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Delete all recent dictations from Hush?", "Clear history",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        _history.Clear();
        HistoryChanged();
    }

    private void ShowNotice(string text)
    {
        _dock.Notify(text);
        if (text.Length > 40)
            ShowWarning(text);
    }

    private void ShowWarning(string text, Exception? error = null)
    {
        if (error != null)
            Trace.TraceWarning("Hush: {0}, {1:X8}", error.GetType().Name, error.HResult);
        MessageText.Text = text;
        Message.Visibility = Visibility.Visible;
    }

    private void CloseMessage(object sender, RoutedEventArgs e) => Message.Visibility = Visibility.Collapsed;
    private async void RecordClick(object sender, RoutedEventArgs e) => await ToggleAsync();
    private void CancelClick(object sender, RoutedEventArgs e) => _session.Cancel();
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Cancel.Visibility == Visibility.Visible)
        {
            _session.Cancel();
            e.Handled = true;
        }
    }

    private System.Threading.Tasks.Task ToggleAsync()
    {
        if (_session.State == SessionState.Ready)
            Message.Visibility = Visibility.Collapsed;
        return _session.ToggleAsync(_options);
    }

    internal void Restore()
    {
        _dock.SetView(DockView.Transient);
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    private void ShowDock(DockView view)
    {
        if (IsVisible)
            Hide();
        _dock.SetView(view);
    }

    private void Minimize(object sender, RoutedEventArgs e) => ShowDock(DockView.Bar);
    private void DockClick(object sender, RoutedEventArgs e) => ShowDock(DockView.Bar);
    private void Maximize(object sender, RoutedEventArgs e) => WindowState =
        WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void HideWindow(object sender, RoutedEventArgs e) => Close();

    private void Quit()
    {
        _quitting = true;
        Close();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_quitting && _tray != null)
        {
            e.Cancel = true;
            ShowDock(DockView.Transient);
            return;
        }
        _meter.Stop();
        _windowsAppearance.Dispose();
        _shortcut?.Dispose();
        _session.Dispose();
        _dock.Close();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Icon?.Dispose();
            _tray.Dispose();
        }
    }
}
