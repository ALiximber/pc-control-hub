using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace PcControlServer.Services;

public sealed record AudioRenderDeviceOption(string Id, string FriendlyName, bool IsVirtualCable);

public sealed class PhoneMicService : IDisposable
{
    private readonly object _lock = new();
    private WasapiOut? _wasapiOut;
    private BufferedWaveProvider? _buffer;
    private int _activeSampleRate = 48000;
    private int _activeChannels = 1;

    private string? _selectedDeviceId;
    private string _selectedDeviceName = "Predeterminado";
    private bool _isVirtualCableSelected;
    private bool _playbackEnabled;
    private bool _isActive;
    private float _currentLevel;

    public event Action<bool>? MicStateChanged;
    public event Action<float>? AudioLevelChanged;

    public bool IsActive { get { lock (_lock) return _isActive; } }
    public float CurrentLevel { get { lock (_lock) return _currentLevel; } }
    public bool PlaybackEnabled { get { lock (_lock) return _playbackEnabled; } }
    public string SelectedDeviceId { get { lock (_lock) return _selectedDeviceId ?? string.Empty; } }
    public string SelectedDeviceName { get { lock (_lock) return _selectedDeviceName; } }
    public bool IsVirtualCableSelected { get { lock (_lock) return _isVirtualCableSelected; } }

    public PhoneMicService()
    {
        AutoSelectBestOutputDevice();
    }

    public IReadOnlyList<AudioRenderDeviceOption> GetOutputDevices()
    {
        List<AudioRenderDeviceOption> devices = [];
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDeviceCollection col = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (MMDevice dev in col)
            {
                using (dev)
                {
                    bool isVirtual = IsVirtualAudioCableName(dev.FriendlyName);
                    devices.Add(new AudioRenderDeviceOption(dev.ID, dev.FriendlyName, isVirtual));
                }
            }
        }
        catch
        {
            // Ignore audio enumeration failure
        }
        return devices;
    }

    public void SelectOutputDevice(string deviceId, bool enablePlayback)
    {
        IReadOnlyList<AudioRenderDeviceOption> all = GetOutputDevices();
        AudioRenderDeviceOption? match = all.FirstOrDefault(d =>
            string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));

        lock (_lock)
        {
            if (match is not null)
            {
                _selectedDeviceId = match.Id;
                _selectedDeviceName = match.FriendlyName;
                _isVirtualCableSelected = match.IsVirtualCable;
            }
            _playbackEnabled = enablePlayback;
            RebuildOutputPipelineUnsafe();
        }
    }

    public void SetPlaybackEnabled(bool enabled)
    {
        lock (_lock)
        {
            _playbackEnabled = enabled;
            RebuildOutputPipelineUnsafe();
        }
    }

    public async Task HandleMicUploadAsync(WebSocket socket, CancellationToken appStoppingToken)
    {
        SetActiveState(true);

        byte[] receiveBuffer = new byte[32 * 1024];
        using var frameStream = new MemoryStream(64 * 1024);

        try
        {
            lock (_lock)
            {
                RebuildOutputPipelineUnsafe();
            }

            while (socket.State == WebSocketState.Open && !appStoppingToken.IsCancellationRequested)
            {
                frameStream.SetLength(0);
                WebSocketReceiveResult result;

                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(receiveBuffer), appStoppingToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (frameStream.Length + result.Count > 512 * 1024)
                    {
                        return;
                    }

                    frameStream.Write(receiveBuffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Text && frameStream.Length > 0)
                {
                    string json = Encoding.UTF8.GetString(frameStream.GetBuffer(), 0, (int)frameStream.Length);
                    ParseMicInit(json);
                }
                else if (result.MessageType == WebSocketMessageType.Binary && frameStream.Length >= 2)
                {
                    byte[] pcm = frameStream.ToArray();
                    float level = ComputeRmsLevel(pcm);
                    lock (_lock)
                    {
                        _currentLevel = level;
                        if (_playbackEnabled && _buffer is not null)
                        {
                            _buffer.AddSamples(pcm, 0, pcm.Length);
                        }
                    }
                    AudioLevelChanged?.Invoke(level);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (WebSocketException)
        {
            // Disconnected
        }
        finally
        {
            lock (_lock)
            {
                _currentLevel = 0f;
                StopOutputPipelineUnsafe();
            }
            AudioLevelChanged?.Invoke(0f);
            SetActiveState(false);
        }
    }

    private void AutoSelectBestOutputDevice()
    {
        IReadOnlyList<AudioRenderDeviceOption> devices = GetOutputDevices();
        AudioRenderDeviceOption? virtualCable = devices.FirstOrDefault(d => d.IsVirtualCable);
        if (virtualCable is not null)
        {
            _selectedDeviceId = virtualCable.Id;
            _selectedDeviceName = virtualCable.FriendlyName;
            _isVirtualCableSelected = true;
            _playbackEnabled = true; // Auto-route silently into Virtual Audio Cable (real Windows Mic!)
            return;
        }

        AudioRenderDeviceOption? fallback = devices.FirstOrDefault();
        if (fallback is not null)
        {
            _selectedDeviceId = fallback.Id;
            _selectedDeviceName = fallback.FriendlyName;
            _isVirtualCableSelected = false;
            _playbackEnabled = false; // Default OFF on speakers to avoid acoustic feedback howling
        }
    }

    private void ParseMicInit(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            int newRate = _activeSampleRate;
            int newCh = _activeChannels;

            if (root.TryGetProperty("sampleRate", out var sr) && sr.TryGetInt32(out int parsedSr) && parsedSr >= 8000 && parsedSr <= 96000)
                newRate = parsedSr;
            if (root.TryGetProperty("channels", out var ch) && ch.TryGetInt32(out int parsedCh) && parsedCh is 1 or 2)
                newCh = parsedCh;

            lock (_lock)
            {
                if (newRate != _activeSampleRate || newCh != _activeChannels)
                {
                    _activeSampleRate = newRate;
                    _activeChannels = newCh;
                    RebuildOutputPipelineUnsafe();
                }
            }
        }
        catch
        {
            // Ignore malformed init
        }
    }

    private void RebuildOutputPipelineUnsafe()
    {
        StopOutputPipelineUnsafe();

        if (!_isActive || !_playbackEnabled)
        {
            return;
        }

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDevice? targetDevice = null;
            if (!string.IsNullOrEmpty(_selectedDeviceId))
            {
                try
                {
                    targetDevice = enumerator.GetDevice(_selectedDeviceId);
                }
                catch
                {
                    targetDevice = null;
                }
            }

            targetDevice ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Communications);
            if (targetDevice is null)
            {
                return;
            }

            var inputFormat = new WaveFormat(_activeSampleRate, 16, _activeChannels);
            var buffered = new BufferedWaveProvider(inputFormat)
            {
                DiscardOnBufferOverflow = true,
                BufferDuration = TimeSpan.FromMilliseconds(160)
            };

            ISampleProvider sampleProvider = buffered.ToSampleProvider();
            int deviceChannels = targetDevice.AudioClient.MixFormat.Channels;
            int deviceRate = targetDevice.AudioClient.MixFormat.SampleRate;

            if (_activeChannels == 1 && deviceChannels >= 2)
            {
                sampleProvider = new MonoToStereoSampleProvider(sampleProvider);
            }

            if (_activeSampleRate != deviceRate && deviceRate > 0)
            {
                sampleProvider = new WdlResamplingSampleProvider(sampleProvider, deviceRate);
            }

            var output = new WasapiOut(targetDevice, AudioClientShareMode.Shared, useEventSync: false, latency: 40);
            output.Init(sampleProvider);
            output.Play();

            _buffer = buffered;
            _wasapiOut = output;
        }
        catch
        {
            StopOutputPipelineUnsafe();
        }
    }

    private void StopOutputPipelineUnsafe()
    {
        try
        {
            _wasapiOut?.Stop();
            _wasapiOut?.Dispose();
        }
        catch
        {
            // Ignore stop error
        }
        _wasapiOut = null;
        _buffer = null;
    }

    private void SetActiveState(bool active)
    {
        bool changed;
        lock (_lock)
        {
            changed = _isActive != active;
            _isActive = active;
        }
        if (changed)
        {
            MicStateChanged?.Invoke(active);
        }
    }

    private static bool IsVirtualAudioCableName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Virtual Audio", StringComparison.OrdinalIgnoreCase);
    }

    private static float ComputeRmsLevel(byte[] pcm16)
    {
        int samples = pcm16.Length / 2;
        if (samples <= 0) return 0f;

        double sumSq = 0;
        ReadOnlySpan<byte> span = pcm16.AsSpan();
        for (int i = 0; i < samples; i++)
        {
            short s = BinaryPrimitives.ReadInt16LittleEndian(span.Slice(i * 2, 2));
            double norm = s / 32768.0;
            sumSq += norm * norm;
        }
        double rms = Math.Sqrt(sumSq / samples);
        return (float)Math.Clamp(rms * 3.2, 0.0, 1.0);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            StopOutputPipelineUnsafe();
        }
    }
}
