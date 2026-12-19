using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MacControlServer.Services;

public sealed class MacPowerService
{
    [DllImport("/System/Library/PrivateFrameworks/login.framework/Versions/Current/login")]
    private static extern int SACLockScreenImmediate();

    public bool ExecutePowerAction(string action, out string errorMessage)
    {
        errorMessage = string.Empty;
        if (!OperatingSystem.IsMacOS())
        {
            errorMessage = "Servicio exclusivo de macOS.";
            return false;
        }

        try
        {
            switch ((action ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "lock":
                    try
                    {
                        _ = SACLockScreenImmediate();
                    }
                    catch
                    {
                        RunProcess("/usr/bin/pmset", ["displaysleepnow"]);
                    }
                    return true;

                case "sleep":
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(150);
                        RunProcess("/usr/bin/pmset", ["sleepnow"]);
                    });
                    return true;

                case "restart":
                    RunProcess("/usr/bin/osascript", ["-e", "tell application \"System Events\" to restart"]);
                    return true;

                case "shutdown":
                    RunProcess("/usr/bin/osascript", ["-e", "tell application \"System Events\" to shut down"]);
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

    private static void RunProcess(string fileName, string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }
        Process.Start(psi);
    }
}
