using NAudio.CoreAudioApi;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class AudioService : IDisposable
{
    private readonly InputService _inputService;
    private readonly WebSocketConnectionManager _wsManager;
    private readonly object _deviceLock = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _defaultDevice;
    private int _lastBroadcastLevel = -1;
    private bool? _lastBroadcastMuted;

    public AudioService(InputService inputService, WebSocketConnectionManager wsManager)
    {
        _inputService = inputService;
        _wsManager = wsManager;
        InitializeEndpoint();
    }

    private void InitializeEndpoint()
    {
        lock (_deviceLock)
        {
            DetachDeviceUnsafe();
            try
            {
                _enumerator ??= new MMDeviceEnumerator();
                if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    _defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    _defaultDevice.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
                }
            }
            catch
            {
                _defaultDevice = null;
            }
        }
    }

    private MMDevice? GetOrRefreshDeviceUnsafe()
    {
        if (_defaultDevice is not null)
        {
            try
            {
                _ = _defaultDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                return _defaultDevice;
            }
            catch
            {
                DetachDeviceUnsafe();
            }
        }

        try
        {
            _enumerator ??= new MMDeviceEnumerator();
            if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                _defaultDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _defaultDevice.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
            }
        }
        catch
        {
            _defaultDevice = null;
        }

        return _defaultDevice;
    }

    public VolumeStateMessage GetVolumeState()
    {
        lock (_deviceLock)
        {
            MMDevice? device = GetOrRefreshDeviceUnsafe();
            if (device is null)
            {
                return new VolumeStateMessage { Level = 0, IsMuted = false };
            }

            try
            {
                int level = (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100.0f);
                level = Math.Clamp(level, 0, 100);
                bool muted = device.AudioEndpointVolume.Mute;
                return new VolumeStateMessage { Level = level, IsMuted = muted };
            }
            catch
            {
                return new VolumeStateMessage { Level = 0, IsMuted = false };
            }
        }
    }

    public VolumeStateMessage SetMasterVolume(int level)
    {
        int clamped = Math.Clamp(level, 0, 100);
        lock (_deviceLock)
        {
            MMDevice? device = GetOrRefreshDeviceUnsafe();
            if (device is not null)
            {
                try
                {
                    device.AudioEndpointVolume.MasterVolumeLevelScalar = clamped / 100.0f;
                    if (clamped > 0 && device.AudioEndpointVolume.Mute)
                    {
                        device.AudioEndpointVolume.Mute = false;
                    }
                }
                catch
                {
                    // Ignore transient COM audio reset
                }
            }
        }

        VolumeStateMessage state = GetVolumeState();
        BroadcastVolumeStateIfChanged(state);
        return state;
    }

    public VolumeStateMessage ToggleMute()
    {
        lock (_deviceLock)
        {
            MMDevice? device = GetOrRefreshDeviceUnsafe();
            if (device is not null)
            {
                try
                {
                    device.AudioEndpointVolume.Mute = !device.AudioEndpointVolume.Mute;
                }
                catch
                {
                    // Ignore transient COM error
                }
            }
        }

        VolumeStateMessage state = GetVolumeState();
        BroadcastVolumeStateIfChanged(state, force: true);
        return state;
    }

    public bool HandleMediaAction(string action)
    {
        switch (action.ToLowerInvariant())
        {
            case "play_pause":
                _inputService.SendMediaKey(InputService.VK_MEDIA_PLAY_PAUSE);
                return true;
            case "next":
                _inputService.SendMediaKey(InputService.VK_MEDIA_NEXT_TRACK);
                return true;
            case "prev":
                _inputService.SendMediaKey(InputService.VK_MEDIA_PREV_TRACK);
                return true;
            case "mute":
                _ = ToggleMute();
                return true;
            default:
                return false;
        }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        int level = Math.Clamp((int)Math.Round(data.MasterVolume * 100.0f), 0, 100);
        var msg = new VolumeStateMessage
        {
            Level = level,
            IsMuted = data.Muted
        };

        BroadcastVolumeStateIfChanged(msg);
    }

    private void BroadcastVolumeStateIfChanged(VolumeStateMessage state, bool force = false)
    {
        if (!force && state.Level == _lastBroadcastLevel && state.IsMuted == _lastBroadcastMuted)
        {
            return;
        }

        _lastBroadcastLevel = state.Level;
        _lastBroadcastMuted = state.IsMuted;

        if (_wsManager.HasConnectedClients)
        {
            _ = Task.Run(() => _wsManager.BroadcastAsync(state));
        }
    }

    private void DetachDeviceUnsafe()
    {
        if (_defaultDevice is not null)
        {
            try
            {
                _defaultDevice.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
            }
            catch
            {
                // Ignore if already disconnected
            }

            try
            {
                _defaultDevice.Dispose();
            }
            catch
            {
                // Ignore COM disposal fault
            }

            _defaultDevice = null;
        }
    }

    public void Dispose()
    {
        lock (_deviceLock)
        {
            DetachDeviceUnsafe();
            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}
