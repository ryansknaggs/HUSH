using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Hush.AI;

namespace Hush.Views;

public partial class ProviderCard : UserControl
{
    private sealed record ChoiceItem(Provider Id, string Name)
    {
        public override string ToString() => Name;
    }
    private bool _speech, _loading;
    private AiOptions _saved = new();
    private readonly HashSet<Provider> _removed = [];
    internal event Action? Changed;

    public ProviderCard() => InitializeComponent();

    private Provider Selected => Choice.SelectedValue is Provider id ? id : Provider.Local;

    internal void Display(bool speech, AiOptions options)
    {
        _speech = speech;
        _saved = options;
        _removed.Clear();
        Title.Text = speech ? "Speech to text" : "Text cleanup";
        Symbol.Text = speech ? "\uE720" : "\uE70F";
        System.Windows.Automation.AutomationProperties.SetName(Choice, Title.Text);
        Choice.ItemsSource = Enum.GetValues<Provider>()
            .Where(id => id == Provider.Local || id.IsSpeech() == speech)
            .Select(id => new ChoiceItem(id, id switch
            {
                Provider.Local => speech ? "On device · Parakeet" : "On device · No API",
                Provider.OpenAI => "OpenAI (ChatGPT)",
                _ => id.Label()
            })).ToArray();
        Choice.SelectedValue = speech ? options.Speech : options.Cleanup;
        Fill();
    }

    private void Choose(object sender, SelectionChangedEventArgs e)
    {
        if (Choice.SelectedIndex < 0)
            return;
        Fill();
        Changed?.Invoke();
    }

    private void Fill()
    {
        _loading = true;
        var id = Selected;
        var saved = _removed.Contains(id) ? null : _saved.Connections.GetValueOrDefault(id);
        var config = saved ?? AiConnection.Defaults(id);
        Fields.Visibility = id == Provider.Local ? Visibility.Collapsed : Visibility.Visible;
        Custom.Visibility = id.IsCustom() ? Visibility.Visible : Visibility.Collapsed;
        Model.Text = config.Model;
        Endpoint.Text = config.Endpoint;
        Secret.Password = config.Key;
        KeyLabel.Text = id.IsCustom() ? "API key (optional)" : "API key";
        Forget.Visibility = saved == null ? Visibility.Collapsed : Visibility.Visible;
        Explanation.Text = id switch
        {
            Provider.Local when _speech => "Free and offline. Parakeet uses this PC’s memory and processor to transcribe speech.",
            Provider.Local => "Keep dictionary and filler settings. Local English self-correction works with Parakeet.",
            Provider.CustomSpeech => "Sends each recording to your transcription endpoint. Both local models stay off.",
            Provider.Custom => "Sends only the current transcript to your chat completions endpoint for correction.",
            _ when _speech => $"Sends each recording to {id.Label()}. Saves memory by turning off both local models.",
            _ => $"Sends only the current transcript to {id.Label()} for punctuation and corrections."
        };
        _loading = false;
    }

    private void AddressChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading)
            return;
        // A credential saved for one server must never follow an edited URL.
        Secret.Clear();
        Changed?.Invoke();
    }

    private void Edited(object sender, RoutedEventArgs e)
    {
        if (!_loading)
            Changed?.Invoke();
    }

    private void ForgetClick(object sender, RoutedEventArgs e)
    {
        _removed.Add(Selected);
        Choice.SelectedValue = Provider.Local;
    }

    internal AiOptions Apply(AiOptions options)
    {
        foreach (var id in _removed)
            options = options.Forget(id);
        var connection = new AiConnection(Model.Text.Trim(), Secret.Password.Trim(), Endpoint.Text.Trim());
        if (Selected != Provider.Local && connection.Validate(Selected) is string problem)
            throw new ArgumentException($"{Title.Text} — {problem}");
        return options.Select(_speech, Selected, connection);
    }
}
