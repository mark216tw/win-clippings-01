using Clippings.Core.Helpers;
using Clippings.Core.Models;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Clippings.Platform.Capture;

internal sealed class MicrophoneAudioCapture : IDisposable
{
    private readonly object _sync = new();
    private readonly RecordingControl _control;
    private readonly WasapiCapture _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly MediaFoundationResampler _resampler;
    private readonly double _gain;
    private Exception? _failure;
    private bool _started;
    private bool _stopping;
    private bool _disposed;

    public MicrophoneAudioCapture(RecordingControl control, double gain = 1.0)
    {
        _control = control;
        _gain = double.IsFinite(gain) && gain > 0 ? gain : 1.0;
        try
        {
            _capture = new WasapiCapture();
            _buffer = new BufferedWaveProvider(_capture.WaveFormat)
            {
                BufferDuration = TimeSpan.FromSeconds(2),
                DiscardOnBufferOverflow = true,
                ReadFully = true,
            };
            _resampler = new MediaFoundationResampler(
                _buffer,
                new WaveFormat(
                    SystemAudioLoopbackCapture.SampleRate,
                    SystemAudioLoopbackCapture.BitsPerSample,
                    SystemAudioLoopbackCapture.ChannelCount))
            {
                ResamplerQuality = 60,
            };
            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("無法初始化麥克風音訊擷取。請確認已連接可用的麥克風裝置。", exception);
        }
    }

    public event EventHandler<Exception>? Failed;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        try
        {
            _capture.StartRecording();
            _started = true;
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("無法開始擷取麥克風聲音。", exception);
        }
    }

    public byte[] ReadPacket()
    {
        lock (_sync)
        {
            if (_failure is not null)
            {
                throw new InvalidOperationException("錄影期間無法繼續擷取麥克風聲音。", _failure);
            }

            var packet = new byte[SystemAudioLoopbackCapture.BytesPerPacket];
            var bytesRead = _resampler.Read(packet, 0, packet.Length);
            if (bytesRead < packet.Length)
            {
                Array.Clear(packet, bytesRead, packet.Length - bytesRead);
            }

            AudioGain.ApplyToBuffer(packet, packet.Length, _gain);
            return packet;
        }
    }

    public void ClearBuffer()
    {
        lock (_sync)
        {
            _buffer.ClearBuffer();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopping = true;
        _capture.DataAvailable -= OnDataAvailable;
        _capture.RecordingStopped -= OnRecordingStopped;
        if (_started)
        {
            _capture.StopRecording();
        }

        _resampler.Dispose();
        _capture.Dispose();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs args)
    {
        if (_disposed || _control.IsPaused)
        {
            return;
        }

        lock (_sync)
        {
            if (!_disposed && !_control.IsPaused)
            {
                _buffer.AddSamples(args.Buffer, 0, args.BytesRecorded);
            }
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs args)
    {
        if (_stopping)
        {
            return;
        }

        var exception = args.Exception ?? new InvalidOperationException("麥克風音訊擷取意外停止。");
        lock (_sync)
        {
            _failure ??= exception;
        }

        Failed?.Invoke(this, exception);
    }
}

internal sealed class MixedRecordingAudioCapture : IDisposable
{
    private readonly SystemAudioLoopbackCapture? _systemAudio;
    private readonly MicrophoneAudioCapture? _microphoneAudio;

    public MixedRecordingAudioCapture(
        RecordingControl control,
        bool includeSystemAudio,
        double systemAudioGain,
        bool includeMicrophone,
        double microphoneGain)
    {
        if (includeSystemAudio)
        {
            _systemAudio = new SystemAudioLoopbackCapture(control, systemAudioGain);
            _systemAudio.Failed += OnSourceFailed;
        }

        if (includeMicrophone)
        {
            try
            {
                _microphoneAudio = new MicrophoneAudioCapture(control, microphoneGain);
                _microphoneAudio.Failed += OnSourceFailed;
            }
            catch
            {
                _systemAudio?.Dispose();
                throw;
            }
        }
    }

    public event EventHandler<Exception>? Failed;

    public void Start()
    {
        _systemAudio?.Start();
        _microphoneAudio?.Start();
    }

    public byte[] ReadPacket()
    {
        if (_systemAudio is not null && _microphoneAudio is not null)
        {
            var sys = _systemAudio.ReadPacket();
            var mic = _microphoneAudio.ReadPacket();
            var mixed = new byte[SystemAudioLoopbackCapture.BytesPerPacket];
            AudioMixer.MixPcm16(sys, mic, mixed);
            return mixed;
        }

        if (_systemAudio is not null)
        {
            return _systemAudio.ReadPacket();
        }

        if (_microphoneAudio is not null)
        {
            return _microphoneAudio.ReadPacket();
        }

        return new byte[SystemAudioLoopbackCapture.BytesPerPacket];
    }

    public void ClearBuffer()
    {
        _systemAudio?.ClearBuffer();
        _microphoneAudio?.ClearBuffer();
    }

    public void Dispose()
    {
        if (_systemAudio is not null)
        {
            _systemAudio.Failed -= OnSourceFailed;
            _systemAudio.Dispose();
        }

        if (_microphoneAudio is not null)
        {
            _microphoneAudio.Failed -= OnSourceFailed;
            _microphoneAudio.Dispose();
        }
    }

    private void OnSourceFailed(object? sender, Exception exception) => Failed?.Invoke(this, exception);
}
