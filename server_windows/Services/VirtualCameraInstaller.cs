using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace PcControlServer.Services;

/// <summary>
/// Instala / desinstala la cámara virtual "PC Control Hub Camera" (filtro DirectShow de 64 bits).
/// El registro es POR USUARIO (HKCU\Software\Classes): no requiere administrador ni deja drivers en el sistema.
/// </summary>
public static class VirtualCameraInstaller
{
    public const string ClsidString = "{7A1E5D52-3C8B-4C0B-9E67-5C0A1B6D2F10}";
    public const string FriendlyName = "PC Control Hub Camera";
    private const string ResourceName = "PcControlHubCam64.dll";
    private const string InprocKey = @"Software\Classes\CLSID\" + ClsidString + @"\InprocServer32";

    private static readonly object Gate = new();

    public static string InstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlHub", "vcam");

    public static string LastStatus { get; private set; } = "Sin comprobar";

    /// <summary>Ruta registrada actualmente en el sistema (o null si no está instalada).</summary>
    public static string? GetRegisteredPath()
    {
        try
        {
            using RegistryKey? k = Registry.CurrentUser.OpenSubKey(InprocKey);
            string? p = k?.GetValue(null) as string;
            return !string.IsNullOrWhiteSpace(p) && File.Exists(p) ? p : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsInstalled()
    {
        string? registered = GetRegisteredPath();
        if (registered is null) return false;
        try
        {
            return string.Equals(registered, ExpectedDllPath(), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Instala si falta o si hay una versión nueva de la DLL. Seguro de llamar en cada arranque.</summary>
    public static (bool Ok, string Message) EnsureInstalled()
    {
        lock (Gate)
        {
            try
            {
                if (IsInstalled())
                {
                    LastStatus = "Instalada";
                    return (true, "La cámara virtual ya estaba instalada.");
                }
                return InstallInternal();
            }
            catch (Exception ex)
            {
                LastStatus = "Error: " + ex.Message;
                return (false, ex.Message);
            }
        }
    }

    public static (bool Ok, string Message) Reinstall()
    {
        lock (Gate)
        {
            try
            {
                return InstallInternal();
            }
            catch (Exception ex)
            {
                LastStatus = "Error: " + ex.Message;
                return (false, ex.Message);
            }
        }
    }

    public static (bool Ok, string Message) Uninstall()
    {
        lock (Gate)
        {
            try
            {
                string? registered = GetRegisteredPath();
                if (registered is not null)
                {
                    RunRegsvr($"/s /u \"{registered}\"");
                }
                // Limpieza por si la DLL ya no existía
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\CLSID\" + ClsidString, false); } catch { }

                CleanupOldVersions(keepPath: null);
                LastStatus = "No instalada";
                return (true, "Cámara virtual desinstalada.");
            }
            catch (Exception ex)
            {
                LastStatus = "Error: " + ex.Message;
                return (false, ex.Message);
            }
        }
    }

    private static (bool Ok, string Message) InstallInternal()
    {
        string dllPath = ExtractDll();
        int code = RunRegsvr($"/s \"{dllPath}\"");
        if (code != 0)
        {
            LastStatus = $"Error al registrar (regsvr32 código {code})";
            return (false, LastStatus);
        }

        if (!IsInstalled())
        {
            LastStatus = "El registro no quedó activo";
            return (false, LastStatus);
        }

        CleanupOldVersions(keepPath: dllPath);
        LastStatus = "Instalada";
        return (true, "Cámara virtual instalada: aparecerá como '" + FriendlyName + "' en tus aplicaciones.");
    }

    private static string ExpectedDllPath()
    {
        byte[] bytes = ReadEmbeddedDll();
        string hash = Convert.ToHexString(SHA256.HashData(bytes))[..10].ToLowerInvariant();
        return Path.Combine(InstallDirectory, $"PcControlHubCam64_{hash}.dll");
    }

    private static string ExtractDll()
    {
        byte[] bytes = ReadEmbeddedDll();
        string hash = Convert.ToHexString(SHA256.HashData(bytes))[..10].ToLowerInvariant();
        Directory.CreateDirectory(InstallDirectory);
        string path = Path.Combine(InstallDirectory, $"PcControlHubCam64_{hash}.dll");
        if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length)
        {
            File.WriteAllBytes(path, bytes);
        }
        return path;
    }

    private static byte[] ReadEmbeddedDll()
    {
        Assembly asm = typeof(VirtualCameraInstaller).Assembly;
        using Stream? s = asm.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("El ejecutable no incluye la DLL de cámara virtual.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static int RunRegsvr(string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "regsvr32.exe"),
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        using Process? p = Process.Start(psi);
        if (p is null) return -1;
        if (!p.WaitForExit(20000))
        {
            try { p.Kill(); } catch { }
            return -2;
        }
        return p.ExitCode;
    }

    private static void CleanupOldVersions(string? keepPath)
    {
        try
        {
            if (!Directory.Exists(InstallDirectory)) return;
            foreach (string f in Directory.GetFiles(InstallDirectory, "PcControlHubCam64_*.dll"))
            {
                if (keepPath is not null && string.Equals(f, keepPath, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(f); } catch { /* en uso por otra app: se limpia luego */ }
            }
        }
        catch
        {
            // Limpieza best-effort
        }
    }
}
