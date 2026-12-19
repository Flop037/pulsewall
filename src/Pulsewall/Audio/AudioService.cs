using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using Pulsewall.Core;

namespace Pulsewall.Audio;

/// <summary>
/// Taps whatever the default output device is playing (WASAPI loopback) and feeds
/// a mono mix into the analyzer. Nothing is recorded to disk or sent anywhere.
/// Follows the default device when it changes (e.g. headphones plugged in).
/// </summary>
public sealed class AudioService : IMMNotificationClient, IDisposable
{
    readonly SpectrumAnalyzer _analyzer;
    readonly object _gate = new();
    MMDeviceEnumerator? _enumerator;
    WasapiLoopbackCapture? _capture;
    float[] _mono = new float[4096];
    bool _running, _disposed;
    int _restartPending;

    public AudioService(SpectrumAnalyzer analyzer) => _analyzer = analyzer;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _running) return;
            _running = true;
            if (_enumerator == null)
            {
                _enumerator = new MMDeviceEnumerator();
                _enumerator.RegisterEndpointNotificationCallback(this);
            }
            StartCaptureLocked();
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _running = false;
            StopCaptureLocked();
            _analyzer.Reset();
        }
    }

    void StartCaptureLocked()
    {
        StopCaptureLocked();
        try
        {
            var capture = new WasapiLoopbackCapture();
            _analyzer.SampleRate = capture.WaveFormat.SampleRate;
            capture.DataAvailable += OnData;
            capture.RecordingStopped += OnStopped;
            capture.StartRecording();
            _capture = capture;
            Log.Write($"Loopback capture started: {capture.WaveFormat}");
        }
        catch (Exception ex)
        {
            Log.Write($"Loopback capture failed: {ex.Message}");
            ScheduleRestart(TimeSpan.FromSeconds(3));
        }
    }

    void StopCaptureLocked()
    {
        var c = _capture;
        _capture = null;
        if (c == null) return;
        c.DataAvailable -= OnData;
        c.RecordingStopped -= OnStopped;
        try { c.StopRecording(); } catch { }
        c.Dispose();
    }

    void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiLoopbackCapture cap || e.BytesRecorded == 0) return;
        var wf = cap.WaveFormat;
        int ch = Math.Max(1, wf.Channels);
        var bytes = e.Buffer.AsSpan(0, e.BytesRecorded);

        if (wf.BitsPerSample == 32) // loopback mix format is IEEE float
        {
            var s = MemoryMarshal.Cast<byte, float>(bytes);
            int frames = s.Length / ch;
            EnsureMono(frames);
            for (int f = 0; f < frames; f++)
            {
                float sum = 0;
                for (int c = 0; c < ch; c++) sum += s[f * ch + c];
                _mono[f] = sum / ch;
            }
            _analyzer.AddSamples(_mono.AsSpan(0, frames));
        }
        else if (wf.BitsPerSample == 16)
        {
            var s = MemoryMarshal.Cast<byte, short>(bytes);
            int frames = s.Length / ch;
            EnsureMono(frames);
            for (int f = 0; f < frames; f++)
            {
                float sum = 0;
                for (int c = 0; c < ch; c++) sum += s[f * ch + c] / 32768f;
                _mono[f] = sum / ch;
            }
            _analyzer.AddSamples(_mono.AsSpan(0, frames));
        }
    }

    void EnsureMono(int frames)
    {
        if (_mono.Length < frames) _mono = new float[frames * 2];
    }

    void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null)
        {
            Log.Write($"Loopback capture stopped with error: {e.Exception.Message}");
            ScheduleRestart(TimeSpan.FromSeconds(2));
        }
    }

    void ScheduleRestart(TimeSpan delay)
    {
        if (Interlocked.Exchange(ref _restartPending, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(delay);
            Interlocked.Exchange(ref _restartPending, 0);
            lock (_gate)
            {
                if (_running && !_disposed) StartCaptureLocked();
            }
        });
    }

    // IMMNotificationClient. Never touch capture inside these callbacks; hop off the thread.
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia)
        {
            Log.Write("Default output device changed; restarting capture.");
            ScheduleRestart(TimeSpan.FromMilliseconds(600));
        }
    }
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
    public void OnDeviceAdded(string pwstrDeviceId) { }
    public void OnDeviceRemoved(string deviceId) { }
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _running = false;
            StopCaptureLocked();
            if (_enumerator != null)
            {
                try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
                _enumerator.Dispose();
            }
        }
    }
}
