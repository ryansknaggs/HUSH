using System;
using Hush.AI;
using System.Runtime.InteropServices;
using System.Windows;
using AutomationProperties = System.Windows.Automation.AutomationProperties;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Hush.Dictation;
using Hush.Windows;

namespace Hush.Views;

internal enum DockView { Transient, Bar, Compact, Panel }

public partial class DictationDock : Window
{
    private readonly DispatcherTimer _dismiss = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DockPlacement _placement;
    private DockPosition _position = new();
    private DockView _view;
    private SessionState _state = SessionState.Loading;

    internal event Action? RecordRequested;
    internal event Action? CancelRequested;
    internal event Action? RestoreRequested;
    internal event Action<DockView>? ViewRequested;
    internal event Action<DockPosition>? PositionChanged;

    public DictationDock()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            // Click a control without taking the text cursor away from another app.
            const int extendedStyle = -20, noActivate = 0x08000000, tool = 0x80;
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLong(handle, extendedStyle, GetWindowLong(handle, extendedStyle) | noActivate | tool);
        };
        _placement = new DockPlacement(this, Grip);
        _placement.Moved += position => PositionChanged?.Invoke(position);
        _placement.Clicked += () =>
        {
            if (_view != DockView.Bar)
                return;
            if (_state == SessionState.Unavailable)
                RestoreRequested?.Invoke();
            else if (_state is SessionState.Ready or SessionState.Recording)
                RecordRequested?.Invoke();
        };
        _dismiss.Tick += (_, _) =>
        {
            _dismiss.Stop();
            RefreshVisibility();
        };
        Closed += (_, _) => _dismiss.Stop();
    }

    internal void SetPosition(DockPosition position)
    {
        _position = position;
        ArrangeDock();
    }

    internal void SetView(DockView view)
    {
        _view = view;
        _dismiss.Stop();
        ArrangeDock();
        RefreshVisibility();
    }

    private void ArrangeDock()
    {
        bool expanded = _view == DockView.Panel;
        bool mini = _view == DockView.Bar;
        bool vertical = !expanded && _position.Edge != DockEdge.Bottom;
        Panel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        Strip.Visibility = expanded || mini ? Visibility.Collapsed : Visibility.Visible;
        MiniBar.Visibility = mini ? Visibility.Visible : Visibility.Collapsed;
        Dots.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        DockBody.Margin = new Thickness(mini ? 0 : 5);
        Shell.BorderThickness = new Thickness(mini ? 0 : 1);
        if (mini)
            Shell.Background = Brushes.Transparent;
        else
            Shell.SetResourceReference(BackgroundProperty, "RecorderBackground");
        Shell.CornerRadius = new CornerRadius(expanded ? 18 : 23);
        Strip.Orientation = vertical ? Orientation.Vertical : Orientation.Horizontal;
        DockPanel.SetDock(Grip, vertical ? Dock.Top : Dock.Left);
        Grip.Width = vertical || mini ? double.NaN : 20;
        Grip.Height = vertical && !mini ? 20 : double.NaN;
        Grip.Cursor = mini ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.SizeAll;
        Dots.LayoutTransform = StripWaveBox.LayoutTransform = MiniBar.LayoutTransform =
            vertical ? new RotateTransform(90) : Transform.Identity;
        UpdateBar();
        Expand.Content = _position.Edge switch
        {
            DockEdge.Left => "\uE76C",
            DockEdge.Right => "\uE76B",
            _ => "\uE70E"
        };
        DockPanel.SetDock(Notice, _position.Edge switch
        {
            DockEdge.Left => Dock.Right,
            DockEdge.Right => Dock.Left,
            _ => Dock.Top
        });
        _placement.Apply(_position);
    }

    private void UpdateBar()
    {
        bool recording = _state == SessionState.Recording;
        bool busy = _state is SessionState.Loading or SessionState.Transcribing or SessionState.Correcting;
        Track.Height = recording ? 28 : 10;
        Track.CornerRadius = new CornerRadius(Track.Height / 2);
        Track.Width = recording ? 94 : 86;
        Track.Opacity = busy ? .68 : 1;
        Track.SetResourceReference(Border.BackgroundProperty, busy ? "AccentStrong" : "RecorderBackground");
        MiniWave.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        string action = _state switch
        {
            SessionState.Unavailable => "Open Hush to check the model",
            SessionState.Recording => "Stop dictation",
            SessionState.Loading => "Loading",
            SessionState.Correcting => "Correcting",
            SessionState.Transcribing => "Transcribing",
            _ => "Start dictation"
        };
        bool mini = _view == DockView.Bar;
        AutomationProperties.SetName(Grip, mini ? $"Mini bar · {action}" : "Drag dock");
        Grip.ToolTip = mini ? $"{action} · Drag to move · Right-click for options" : "Drag to the left, right or bottom of a screen";
    }

    internal void SetSession(SessionState state, bool held, string? shortcut, AiOptions? ai = null)
    {
        _state = state;
        UpdateBar();
        _dismiss.Stop();
        bool recording = state == SessionState.Recording;
        bool busy = state is SessionState.Loading or SessionState.Transcribing or SessionState.Correcting;
        string action = state switch
        {
            SessionState.Loading => "Loading…",
            SessionState.Unavailable => "Retry",
            SessionState.Transcribing => "Transcribing",
            SessionState.Correcting => "Correcting",
            SessionState.Recording => "Stop dictation",
            _ => "Start dictation"
        };
        PanelTitle.Text = state switch
        {
            SessionState.Loading => "Getting ready",
            SessionState.Unavailable => "Model unavailable",
            SessionState.Transcribing => "Transcribing…",
            SessionState.Correcting => "Correcting…",
            SessionState.Recording => "Listening   00:00",
            _ => "Ready to dictate"
        };
        PanelHint.Text = state switch
        {
            SessionState.Loading => "Loading the speech model",
            SessionState.Unavailable => "Open Hush to check the model",
            SessionState.Transcribing => ai?.UsesSpeechApi == true ? $"Audio to {ai.Speech.Label()}" : "Processing on this device",
            SessionState.Correcting => $"Text to {ai?.Cleanup.Label()}",
            SessionState.Recording => held ? "Release the shortcut to finish" : "Click Stop to finish",
            _ => shortcut == null ? "Click the mic to record" : $"Hold {shortcut.Replace("+", " + ")}"
        };
        StripBusy.Visibility = busy || state == SessionState.Unavailable ? Visibility.Visible : Visibility.Collapsed;
        StripBusy.Text = action;
        StripWave.Visibility = StripBusy.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        StripRecord.IsEnabled = PanelRecord.IsEnabled = !busy;
        StripRecord.Content = PanelIcon.Text = recording ? "\uE71A" : "\uE720";
        if (recording)
            StripRecord.Background = PanelRecord.Background = Brushes.LightSalmon;
        else
        {
            StripRecord.SetResourceReference(BackgroundProperty, "Accent");
            PanelRecord.SetResourceReference(BackgroundProperty, "Accent");
        }
        StripRecord.ToolTip = PanelLabel.Text = action;
        AutomationProperties.SetName(StripRecord, action);
        AutomationProperties.SetName(PanelRecord, action);
        Time.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        Discard.Visibility = PanelDiscard.Visibility = recording || state == SessionState.Correcting ||
            (state == SessionState.Transcribing && ai?.UsesSpeechApi == true) ? Visibility.Visible : Visibility.Collapsed;
        Time.Text = "00:00";
        if (recording)
            Pulse(0, TimeSpan.Zero);
        else
        {
            StripWave.Reset();
            MiniWave.Reset();
            PanelWave.Reset();
        }
        RefreshVisibility();
    }

    internal void Pulse(float level, TimeSpan elapsed)
    {
        string time = elapsed.ToString(@"mm\:ss");
        if (_view == DockView.Bar)
            MiniWave.Pulse(level, elapsed.TotalSeconds);
        else if (_view == DockView.Panel)
        {
            PanelTitle.Text = $"Listening   {time}";
            PanelWave.Pulse(level, elapsed.TotalSeconds);
        }
        else
        {
            Time.Text = time;
            StripWave.Pulse(level, elapsed.TotalSeconds);
        }
    }

    internal void Notify(string message)
    {
        if (_view == DockView.Bar && message == "Text sent to your app")
            return;
        NoticeText.Text = message;
        _dismiss.Stop();
        _dismiss.Start();
        RefreshVisibility();
    }

    private void RefreshVisibility()
    {
        bool showRecorder = _view != DockView.Transient ||
            _state is SessionState.Recording or SessionState.Transcribing or SessionState.Correcting;
        Shell.Visibility = showRecorder ? Visibility.Visible : Visibility.Collapsed;
        Notice.Visibility = _dismiss.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        Notice.Margin = showRecorder ? new Thickness(5) : new Thickness(0);
        if (showRecorder || _dismiss.IsEnabled)
        {
            if (!IsVisible)
                Show();
        }
        else if (IsVisible)
            Hide();
    }

    private void ShowMenu(object sender, RoutedEventArgs e)
    {
        var menu = Shell.ContextMenu;
        menu.PlacementTarget = (Button)sender;
        menu.Placement = _position.Edge switch
        {
            DockEdge.Left => PlacementMode.Right,
            DockEdge.Right => PlacementMode.Left,
            _ => PlacementMode.Top
        };
        menu.IsOpen = true;
    }

    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        BarItem.IsChecked = _view == DockView.Bar;
        CompactItem.IsChecked = _view == DockView.Compact;
        PanelItem.IsChecked = _view == DockView.Panel;
        foreach (var item in ((ContextMenu)sender).Items)
            if (item is MenuItem { Tag: string tag } option)
                option.IsChecked = tag == _position.Edge.ToString();
    }

    private void ChooseEdge(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse<DockEdge>(tag, out var edge))
            PositionChanged?.Invoke(_position with { Edge = edge, Offset = .5 });
    }

    private void ShowBar(object sender, RoutedEventArgs e) => ViewRequested?.Invoke(DockView.Bar);
    private void ShowCompact(object sender, RoutedEventArgs e) => ViewRequested?.Invoke(DockView.Compact);
    private void ShowPanel(object sender, RoutedEventArgs e) => ViewRequested?.Invoke(DockView.Panel);
    private void HideDock(object sender, RoutedEventArgs e) => ViewRequested?.Invoke(DockView.Transient);
    private void OpenMain(object sender, RoutedEventArgs e) => RestoreRequested?.Invoke();
    private void RecordClick(object sender, RoutedEventArgs e) => RecordRequested?.Invoke();
    private void CancelClick(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int value);
}
