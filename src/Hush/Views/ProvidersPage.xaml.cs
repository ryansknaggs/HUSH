using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Hush.AI;

namespace Hush.Views;

public partial class ProvidersPage : UserControl
{
    private AiOptions _options = new();
    private CancellationTokenSource? _test;
    internal event Func<AiOptions, bool>? Requested;

    public ProvidersPage()
    {
        InitializeComponent();
        Speech.Changed += Edited;
        Cleanup.Changed += Edited;
        IsVisibleChanged += (_, _) => { if (!IsVisible) _test?.Cancel(); };
    }

    private void Edited() => Status.Text = "Changes take effect when you apply them.";

    private async void TestConnection(object sender, RoutedEventArgs e)
    {
        if (_test != null)
        {
            _test.Cancel();
            return;
        }
        using var cancel = new CancellationTokenSource();
        try
        {
            var options = Cleanup.Apply(Speech.Apply(_options));
            if (!options.UsesSpeechApi && !options.UsesTextApi)
            {
                Status.Text = "Both steps run on this PC. No API connection is needed.";
                return;
            }
            _test = cancel;
            Speech.IsEnabled = Cleanup.IsEnabled = Save.IsEnabled = Offline.IsEnabled = false;
            Test.Content = "Cancel test";
            if (options.UsesSpeechApi)
            {
                Status.Text = $"Testing {options.Speech.Label()} with one second of silence…";
                await ProviderClient.Shared.TranscribeAsync(options, new float[RecordingFormat.SampleRate], cancel.Token);
            }
            if (options.UsesTextApi)
            {
                cancel.Token.ThrowIfCancellationRequested();
                Status.Text = $"Testing {options.Cleanup.Label()} with a sample sentence…";
                await ProviderClient.Shared.CorrectAsync(options, "This is a test.", cancel.Token);
            }
            Status.Text = "Connected. Apply changes to use these settings.";
        }
        catch (ArgumentException ex) { Status.Text = ex.Message; }
        catch (OperationCanceledException) { Status.Text = "Test canceled."; }
        catch (ProviderException ex) { Status.Text += " " + ex.Message; }
        finally
        {
            _test = null;
            Speech.IsEnabled = Cleanup.IsEnabled = Save.IsEnabled = Offline.IsEnabled = true;
            Test.Content = "Test connection";
        }
    }

    internal void Display(AiOptions options)
    {
        _options = options;
        Speech.Display(true, options);
        Cleanup.Display(false, options);
        Status.Text = "";
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        try { Commit(Cleanup.Apply(Speech.Apply(_options))); }
        catch (ArgumentException ex) { Status.Text = ex.Message; }
    }

    private void UseLocal(object sender, RoutedEventArgs e) =>
        Commit(_options with { Speech = Provider.Local, Cleanup = Provider.Local });

    private void Commit(AiOptions options)
    {
        if (Requested?.Invoke(options) != true)
        {
            Status.Text = "Couldn’t save changes. Your previous choices are still active.";
            return;
        }
        Display(options);
        Status.Text = "Saved. Your next dictation will use these settings.";
    }
}
