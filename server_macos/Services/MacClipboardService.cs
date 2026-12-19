using System.Diagnostics;
using System.Text;
using MacControlServer.Models;

namespace MacControlServer.Services;

public sealed class MacClipboardService : BackgroundService
{
    private readonly WebSocketConnectionManager _wsManager;
    private string _lastKnownText = string.Empty;

    public MacClipboardService(WebSocketConnectionManager wsManager)
    {
        _wsManager = wsManager;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1500));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            // 0% CPU when no client is connected
            if (!_wsManager.HasConnectedClients)
            {
                continue;
            }

            string current = await GetTextAsync();
            if (!string.Equals(current, _lastKnownText, StringComparison.Ordinal))
            {
                _lastKnownText = current;
                await _wsManager.BroadcastAsync(new ClipboardUpdateMessage { Text = current }, stoppingToken);
            }
        }
    }

    public async Task<string> GetTextAsync()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return string.Empty;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/pbpaste",
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment["LANG"] = "en_US.UTF-8";

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return string.Empty;
            }

            string text = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return text ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public async Task<bool> SetTextAsync(string text)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        string safeText = text ?? string.Empty;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/pbcopy",
                RedirectStandardInput = true,
                StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment["LANG"] = "en_US.UTF-8";

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            await proc.StandardInput.WriteAsync(safeText);
            proc.StandardInput.Close();
            await proc.WaitForExitAsync();

            _lastKnownText = safeText;
            if (_wsManager.HasConnectedClients)
            {
                await _wsManager.BroadcastAsync(new ClipboardUpdateMessage { Text = safeText });
            }

            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
