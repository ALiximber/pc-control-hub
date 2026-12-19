using System.Diagnostics;
using MacControlServer.Models;

namespace MacControlServer.Services;

public sealed class MacAudioService
{
    private readonly MacInputService _inputService;
    private readonly WebSocketConnectionManager _wsManager;
    private int _cachedLevel = 50;
    private bool _cachedMuted;
    private long _lastRefreshTicks;

    public MacAudioService(MacInputService inputService, WebSocketConnectionManager wsManager)
    {
        _inputService = inputService;
        _wsManager = wsManager;
        RefreshVolumeFromSystem();
    }

    public VolumeStateMessage GetVolumeState(bool forceRefresh = false)
    {
        long now = Stopwatch.GetTimestamp();
        if (forceRefresh || (now - _lastRefreshTicks) > Stopwatch.Frequency * 2)
        {
            RefreshVolumeFromSystem();
        }

        return new VolumeStateMessage
        {
            Level = _cachedLevel,
            IsMuted = _cachedMuted
        };
    }

    public VolumeStateMessage SetMasterVolume(int level)
    {
        int clamped = Math.Clamp(level, 0, 100);
        _cachedLevel = clamped;
        if (clamped > 0)
        {
            _cachedMuted = false;
        }
        _lastRefreshTicks = Stopwatch.GetTimestamp();

        if (OperatingSystem.IsMacOS())
        {
            string script = clamped > 0
                ? $"set volume output volume {clamped} without output muted"
                : $"set volume output volume 0";
            _ = RunOsaScript(script);
        }

        var state = new VolumeStateMessage
        {
            Level = _cachedLevel,
            IsMuted = _cachedMuted
        };

        if (_wsManager.HasConnectedClients)
        {
            _ = Task.Run(() => _wsManager.BroadcastAsync(state));
        }

        return state;
    }

    public VolumeStateMessage ToggleMute()
    {
        RefreshVolumeFromSystem();
        bool nextMute = !_cachedMuted;
        _cachedMuted = nextMute;
        _lastRefreshTicks = Stopwatch.GetTimestamp();

        if (OperatingSystem.IsMacOS())
        {
            string script = nextMute
                ? "set volume with output muted"
                : "set volume without output muted";
            _ = RunOsaScript(script);
        }

        var state = new VolumeStateMessage
        {
            Level = _cachedLevel,
            IsMuted = _cachedMuted
        };

        if (_wsManager.HasConnectedClients)
        {
            _ = Task.Run(() => _wsManager.BroadcastAsync(state));
        }

        return state;
    }

    public bool HandleMediaAction(string action)
    {
        switch ((action ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "play_pause":
                _inputService.SendMediaKey(MacInputService.NX_KEYTYPE_PLAY);
                return true;
            case "next":
                _inputService.SendMediaKey(MacInputService.NX_KEYTYPE_NEXT);
                return true;
            case "prev":
                _inputService.SendMediaKey(MacInputService.NX_KEYTYPE_PREVIOUS);
                return true;
            case "mute":
                _ = ToggleMute();
                return true;
            default:
                return false;
        }
    }

    private void RefreshVolumeFromSystem()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        try
        {
            string output = RunOsaScript("set s to get volume settings\nreturn (output volume of s as string) & \",\" & (output muted of s as string)");
            string[] parts = output.Trim().Split(',');
            if (parts.Length >= 2)
            {
                if (int.TryParse(parts[0].Trim(), out int vol))
                {
                    _cachedLevel = Math.Clamp(vol, 0, 100);
                }
                if (bool.TryParse(parts[1].Trim(), out bool muted))
                {
                    _cachedMuted = muted;
                }
                _lastRefreshTicks = Stopwatch.GetTimestamp();
            }
        }
        catch
        {
            // Keep cached values if audio device lacks output volume control (e.g. HDMI fixed out)
        }
    }

    private static string RunOsaScript(string script)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/osascript",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(script);

            using Process? p = Process.Start(psi);
            if (p is null)
            {
                return string.Empty;
            }

            string stdout = p.StandardOutput.ReadToEnd();
            p.WaitForExit(1500);
            return stdout;
        }
        catch
        {
            return string.Empty;
        }
    }
}
