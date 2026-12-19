using System;
using System.Windows;
using System.Windows.Controls;
using Hush.Dictation;
using Hush.Windows;

namespace Hush.Views;

public partial class SettingsPage : UserControl
{
    private bool _updating;
    internal event Action<Preferences>? Requested;
    private Preferences _options = new();
    internal event Action<DockEdge>? EdgeChanged;

    public SettingsPage()
    {
        InitializeComponent();
        VersionLabel.Text = $"Hush {typeof(SettingsPage).Assembly.GetName().Version?.ToString(3)}";
        Appearance.ItemsSource = Enum.GetValues<AppearanceMode>();
        Hotkey.ItemsSource = GlobalShortcut.Gestures;
        EdgeSelector.ItemsSource = Enum.GetValues<DockEdge>();
        Colors.Selected += (rgb, saved) => Requested?.Invoke(_options with
        {
            AccentColor = rgb, CustomColors = saved ?? _options.CustomColors
        });
    }

    internal void Display(Preferences options)
    {
        _updating = true;
        _options = options;
        Appearance.SelectedItem = options.Appearance;
        Colors.Display(options);
        Hotkey.SelectedItem = options.Shortcut;
        EdgeSelector.SelectedItem = options.Dock.Edge;
        Typing.IsChecked = options.AutoType;
        Corrections.IsChecked = options.SelfCorrection;
        Corrections.IsEnabled = !options.Multilingual && !options.Ai.UsesSpeechApi;
        CorrectionHint.Text = options.Ai.UsesSpeechApi
            ? "Local correction is off with a speech API. Choose text cleanup in AI providers."
            : options.Multilingual
            ? "Switch to English on the Dictation page to use self-corrections."
            : "Say “Tuesday, actually, make that Wednesday” to keep just “Wednesday”. Runs offline.";
        Fillers.IsChecked = options.CleanFillers;
        Fillers.IsEnabled = !options.Multilingual;
        History.IsChecked = options.RememberHistory;
        _updating = false;
    }

    private void ChangeAppearance(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && Appearance.SelectedItem is AppearanceMode mode)
            Requested?.Invoke(_options with { Appearance = mode });
    }

    private void ChangeEdge(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating && EdgeSelector.SelectedItem is DockEdge edge)
            EdgeChanged?.Invoke(edge);
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (!_updating && Hotkey.SelectedItem is string key)
            Requested?.Invoke(_options with
            {
                Shortcut = key, AutoType = Typing.IsChecked == true, CleanFillers = Fillers.IsChecked == true,
                SelfCorrection = Corrections.IsChecked == true, RememberHistory = History.IsChecked == true
            });
    }
}
