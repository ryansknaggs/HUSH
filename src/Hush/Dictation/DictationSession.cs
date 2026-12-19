using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Hush.Audio;
using Hush.AI;
using Hush.Speech;
using Hush.Windows;

namespace Hush.Dictation;

internal enum SessionState { Loading, Ready, Recording, Transcribing, Correcting, Unavailable }

internal sealed class DictationSession(Dispatcher dispatcher, Func<IAudioCapture> createCapture,
    Func<InsertionTarget> captureTarget, ProviderClient? providerClient = null) : IDisposable
{
    private enum RecordingOrigin { Preview, Dock, Shortcut }

    public DictationSession(Dispatcher dispatcher, Func<IAudioCapture> createCapture)
        : this(dispatcher, createCapture, TextInsertion.CaptureTarget) { }

    private readonly Stopwatch _timer = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Lock _modelLock = new();
    private readonly ProviderClient _api = providerClient ?? ProviderClient.Shared;
    private DictationProcessor? _processor;
    private CancellationTokenSource? _request;
    private SpeechEngine? _engine;
    private IAudioCapture? _mic;
    private Preferences _options = new();
    private InsertionTarget _target;
    private volatile float _level;
    private RecordingOrigin _origin;
    private bool _disposed;

    public SessionState State { get; private set; } = SessionState.Unavailable;
    public bool IsShortcutRecording => State == SessionState.Recording && _origin == RecordingOrigin.Shortcut;
    public float Level => _mic == null ? 0 : _level;
    public TimeSpan Elapsed => _timer.Elapsed;
    public event Action? StateChanged;
    public event Action<string>? Notice;
    public event Action<Transcript>? Completed;

    public async Task LoadAsync(bool multilingual, bool useSpeechApi = false)
    {
        if (_disposed || State is not (SessionState.Unavailable or SessionState.Ready))
            return;

        SetState(SessionState.Loading);
        string path = Path.Combine(AppContext.BaseDirectory, multilingual ? "models" : "models-en");
        try
        {
            await Task.Run(() =>
            {
                lock (_modelLock)
                {
                    _engine?.Dispose();
                    _engine = null;
                    _processor?.Dispose();
                    _processor = null;
                    if (!useSpeechApi && !_shutdown.IsCancellationRequested)
                    {
                        _engine = new SpeechEngine(path);
                        _processor = new DictationProcessor(Path.Combine(AppContext.BaseDirectory, "correction"));
                    }
                }
            });
            SetState(SessionState.Ready);
        }
        catch (Exception ex)
        {
            SetState(SessionState.Unavailable);
            Report("Couldn’t load the model. Check the model files or switch languages below.", ex);
        }
    }

    public void BeginShortcut(Preferences options)
    {
        if (!_disposed && State == SessionState.Ready)
            Start(options, RecordingOrigin.Shortcut);
    }

    public Task EndShortcutAsync() =>
        !_disposed && IsShortcutRecording ? FinishAsync() : Task.CompletedTask;

    public Task ToggleAsync(Preferences options) => ToggleAsync(options, RecordingOrigin.Preview);

    public Task ToggleDockAsync(Preferences options) => ToggleAsync(options, RecordingOrigin.Dock);

    private async Task ToggleAsync(Preferences options, RecordingOrigin origin)
    {
        if (_disposed)
            return;
        switch (State)
        {
            case SessionState.Ready:
                Start(options, origin);
                break;
            case SessionState.Recording:
                await FinishAsync();
                break;
            case SessionState.Unavailable:
                await LoadAsync(options.Multilingual, options.Ai.UsesSpeechApi);
                break;
        }
    }

    private void Start(Preferences options, RecordingOrigin origin)
    {
        _options = options;
        _origin = origin;
        var mic = createCapture();
        _mic = mic;
        _level = 0;
        // Hold peaks for two 25 ms capture intervals so both views see them at 30 fps.
        float previousLevel = 0;
        mic.LevelChanged += level =>
        {
            if (_mic != mic)
                return;
            _level = Math.Max(previousLevel, level);
            previousLevel = level;
        };
        mic.Failed += ex => dispatcher.InvokeAsync(() =>
        {
            if (_mic == mic)
                MicrophoneFailed(ex);
        });
        mic.LimitReached += () => dispatcher.InvokeAsync(async () =>
        {
            if (_mic == mic)
                await FinishAsync();
        });

        try
        {
            bool shouldType = options.AutoType && origin is RecordingOrigin.Dock or RecordingOrigin.Shortcut;
            _target = shouldType ? captureTarget() : default;
            mic.Start(options.DeviceId);
            _timer.Restart();
            SetState(SessionState.Recording);
        }
        catch (Exception ex)
        {
            MicrophoneFailed(ex);
        }
    }

    public void Cancel()
    {
        if (_request != null)
        {
            _request.Cancel();
            return;
        }
        if (State != SessionState.Recording)
            return;

        ReleaseRecording();
        SetState(SessionState.Ready);
        Notice?.Invoke("Recording discarded");
    }

    private void ReleaseRecording()
    {
        _timer.Stop();
        _mic?.Dispose();
        _mic = null;
        _target = default;
    }

    private void MicrophoneFailed(Exception ex)
    {
        ReleaseRecording();
        SetState(SessionState.Ready);
        Report("Can’t record. Check your microphone and Windows microphone permissions.", ex);
    }

    private async Task FinishAsync()
    {
        if (_mic is not { } mic)
            return;

        var target = _target;
        _mic = null;
        _target = default;
        _timer.Stop();
        SetState(SessionState.Transcribing);
        float[] samples;
        try
        {
            using (mic)
                samples = await mic.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            MicrophoneFailed(ex);
            return;
        }

        if (_disposed)
            return;
        ProcessedText result;
        string? warning = null;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _request = request;
        try
        {
            var token = request.Token;
            result = await Task.Run(() => DecodeAsync(samples, token), token);
            token.ThrowIfCancellationRequested();
            if (_options.Ai.UsesTextApi && !string.IsNullOrWhiteSpace(result.Text))
            {
                SetState(SessionState.Correcting);
                try
                {
                    var edited = await _api.CorrectAsync(_options.Ai, result.Text, token);
                    if (edited != result.Text)
                        result = new(edited, result.Original ?? result.Text);
                }
                catch (ProviderException ex)
                {
                    warning = $"Kept the transcript without AI cleanup. {ex.Message}";
                }
                token.ThrowIfCancellationRequested();
            }
            // Dictionary substitutions stay on this PC and run once, after provider processing.
            if (_options.Ai.UsesTextApi)
                result = result with { Text = TranscriptFormatter.Format(result.Text, _options with { CleanFillers = false }) };
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            SetState(SessionState.Ready);
            if (!_disposed)
                Notice?.Invoke("Dictation discarded");
            return;
        }
        catch (ProviderException ex)
        {
            SetState(SessionState.Ready);
            Report($"Speech API failed. {ex.Message} Check AI providers and dictate again.", ex);
            return;
        }
        catch (Exception ex)
        {
            SetState(SessionState.Ready);
            Report("Transcription failed. Try again with a shorter recording.", ex);
            return;
        }
        finally { _request = null; }

        if (_disposed)
            return;
        string text = result.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetState(SessionState.Ready);
            Notice?.Invoke("No speech detected. Check the input level and try again.");
            return;
        }

        var duration = TimeSpan.FromSeconds((double)samples.Length / RecordingFormat.SampleRate);
        Completed?.Invoke(new Transcript(text, DateTimeOffset.Now, duration) { OriginalText = result.Original });
        bool typed = false;
        if (target.IsValid)
        {
            try { typed = await TextInsertion.InsertAsync(target, text); }
            catch (Exception ex) { Trace.TraceWarning("Text insertion failed ({0:X8}).", ex.HResult); }
        }
        SetState(SessionState.Ready);
        if (!_disposed)
        {
            var status = typed ? "Text sent to your app" : "Ready to copy in Hush";
            Notice?.Invoke(warning != null ? $"{status}. {warning}" : result.CorrectionUnavailable
                ? $"{status}. Self-correction unavailable. Check the correction folder and restart Hush."
                : status);
        }
    }

    private async Task<ProcessedText> DecodeAsync(float[] samples, CancellationToken token)
    {
        var options = _options.Ai.UsesTextApi ? _options with { Dictionary = [] } : _options;
        if (options.Ai.UsesSpeechApi)
        {
            if (samples.Length == 0 || !Array.Exists(samples, x => Math.Abs(x) > .0001f))
                return new("");
            string transcript = await _api.TranscribeAsync(options.Ai, samples, token);
            return new(TranscriptFormatter.Format(transcript, options));
        }
        lock (_modelLock)
        {
            token.ThrowIfCancellationRequested();
            var raw = _engine!.Transcribe(samples, token);
            return _processor!.Process(raw, options, token);
        }
    }

    private void SetState(SessionState state)
    {
        if (_disposed)
            return;
        State = state;
        StateChanged?.Invoke();
    }

    private void Report(string message, Exception ex)
    {
        Trace.TraceError("{0} ({1}: {2:X8})", message, ex.GetType().Name, ex.HResult);
        if (!_disposed)
            Notice?.Invoke(message);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _shutdown.Cancel();
        ReleaseRecording();
        lock (_modelLock)
        {
            _processor?.Dispose();
            _engine?.Dispose();
            _engine = null;
        }
        _shutdown.Dispose();
    }
}
