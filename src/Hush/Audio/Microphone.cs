using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Hush.Audio;

public sealed record InputDevice(string Id, string Name);

internal interface IAudioCapture : IDisposable
{
    event Action<float>? LevelChanged;
    event Action? LimitReached;
    event Action<Exception>? Failed;
    void Start(string deviceId);
    Task<float[]> StopAsync();
}

/// <summary>One recording. Events run off the UI thread. Await StopAsync to obtain the samples.</summary>
internal sealed class Microphone : IAudioCapture
{
    private const int PollMilliseconds = 25;
    private readonly Lock _gate = new();
    private Task<float[]>? _recording;
    private volatile bool _stopRequested;
    private bool _disposed;

    public event Action<float>? LevelChanged;
    public event Action? LimitReached;
    public event Action<Exception>? Failed;

    public static IReadOnlyList<InputDevice> ListDevices()
    {
        using var devices = new MMDeviceEnumerator();
        var inputs = new List<InputDevice>();
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            using (device)
                inputs.Add(new InputDevice(device.ID, device.FriendlyName));
        }
        return inputs;
    }

    public void Start(string deviceId)
    {
        ArgumentNullException.ThrowIfNull(deviceId);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_recording != null)
                throw new InvalidOperationException("This microphone session has already started.");

            // WASAPI packet acquisition, release and COM cleanup all belong to the same thread.
            _recording = Task.Factory.StartNew(() => Record(deviceId), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            _ = _recording.ContinueWith(OnFinished, TaskScheduler.Default);
        }
    }

    public Task<float[]> StopAsync()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_recording == null)
                throw new InvalidOperationException("This microphone session has not started.");

            _stopRequested = true;
            return _recording;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _stopRequested = true;
            _recording = null;
        }
    }

    private void OnFinished(Task<float[]> recording)
    {
        var error = recording.Exception?.GetBaseException();
        if (_stopRequested)
            return;

        if (error != null)
            Failed?.Invoke(error);
        else
            LimitReached?.Invoke();
    }

    private float[] Record(string deviceId)
    {
        if (_stopRequested)
            return [];

        using var devices = new MMDeviceEnumerator();
        using var device = OpenDevice(devices, deviceId);
        using var client = device.AudioClient;

        // The shared Windows audio engine handles channel mixing and high-quality resampling.
        client.Initialize(AudioClientShareMode.Shared,
            AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
            TimeSpan.FromMilliseconds(4 * PollMilliseconds).Ticks, 0,
            WaveFormat.CreateIeeeFloatWaveFormat(RecordingFormat.SampleRate, 1), Guid.Empty);

        var capture = client.AudioCaptureClient;
        var packet = new float[client.BufferSize];
        var audio = new SpeechBuffer(RecordingFormat.MaxSamples);
        if (_stopRequested)
            return [];

        client.Start();
        try
        {
            var elapsed = Stopwatch.StartNew();
            var lastData = TimeSpan.Zero;
            while (!_stopRequested && !audio.IsFull && elapsed.Elapsed.TotalSeconds < RecordingFormat.MaxSeconds)
            {
                Thread.Sleep(PollMilliseconds);
                if (_stopRequested)
                    break;

                if (capture.GetNextPacketSize() == 0)
                {
                    if (elapsed.Elapsed - lastData > TimeSpan.FromSeconds(5))
                        throw new TimeoutException("The microphone stopped sending audio. Check the input device.");
                    continue;
                }

                lastData = elapsed.Elapsed;
                float level = 0;
                do
                {
                    int count = ReadPacket(capture, packet);
                    level = Math.Max(level, audio.Append(packet.AsSpan(0, count)));
                } while (!_stopRequested && !audio.IsFull && capture.GetNextPacketSize() > 0);

                LevelChanged?.Invoke(level);
            }
        }
        finally
        {
            client.Stop();
        }
        return audio.ToArray();
    }

    private static MMDevice OpenDevice(MMDeviceEnumerator devices, string deviceId)
    {
        try
        {
            var device = deviceId.Length == 0
                ? devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
                : devices.GetDevice(deviceId);

            if (device.DataFlow == DataFlow.Capture && device.State == DeviceState.Active)
                return device;

            device.Dispose();
        }
        catch (COMException error)
        {
            throw new InvalidOperationException("Microphone unavailable. Check the selected input device.", error);
        }
        throw new InvalidOperationException("Select an active microphone in settings.");
    }

    private static int ReadPacket(AudioCaptureClient capture, float[] packet)
    {
        var data = capture.GetBuffer(out int frames, out var flags);
        try
        {
            if ((flags & AudioClientBufferFlags.Silent) != 0)
                Array.Clear(packet, 0, frames);
            else if (frames != 0)
                Marshal.Copy(data, packet, 0, frames);
            return frames;
        }
        finally
        {
            capture.ReleaseBuffer(frames);
        }
    }
}
