using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PcControlServer.Services;

public sealed class PowerService
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    public bool ExecutePowerAction(string action, out string errorMessage)
    {
        errorMessage = string.Empty;
        try
        {
            switch (action.ToLowerInvariant())
            {
                case "lock":
                    if (!LockWorkStation())
                    {
                        errorMessage = "No se pudo bloquear la sesión de Windows.";
                        return false;
                    }
                    return true;

                case "sleep":
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(150);
                        SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
                    });
                    return true;

                case "restart":
                    StartShutdownCommand("/r /t 0");
                    return true;

                case "shutdown":
                    StartShutdownCommand("/s /t 0");
                    return true;

                default:
                    errorMessage = $"Acción de energía no reconocida: '{action}'.";
                    return false;
            }
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private static void StartShutdownCommand(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "shutdown.exe",
            Arguments = arguments,
            CreateNoWindow = true,
            UseShellExecute = false
        };
        Process.Start(psi);
    }
}
