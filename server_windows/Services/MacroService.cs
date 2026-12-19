using System.Diagnostics;
using System.Text.Json;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class MacroService
{
    private readonly string _macrosPath;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public MacroService()
    {
        _macrosPath = Path.Combine(AppContext.BaseDirectory, "macros.json");
        EnsureDefaultMacrosExist();
    }

    public string MacrosFilePath => _macrosPath;

    public IReadOnlyList<MacroPublicDto> GetPublicMacros()
    {
        IReadOnlyList<MacroDefinition> macros = LoadDefinitions();
        return macros
            .Where(m => !string.IsNullOrWhiteSpace(m.Id) && !string.IsNullOrWhiteSpace(m.Label))
            .Select(m => new MacroPublicDto
            {
                Id = m.Id.Trim(),
                Label = m.Label.Trim(),
                Icon = string.IsNullOrWhiteSpace(m.Icon) ? "bolt" : m.Icon.Trim(),
                ColorHex = string.IsNullOrWhiteSpace(m.ColorHex) ? "#00E5FF" : m.ColorHex.Trim()
            })
            .ToList();
    }

    public MacroResultMessage ExecuteMacro(string macroId)
    {
        if (string.IsNullOrWhiteSpace(macroId))
        {
            return new MacroResultMessage
            {
                MacroId = string.Empty,
                Success = false,
                Message = "El identificador de macro está vacío."
            };
        }

        IReadOnlyList<MacroDefinition> macros = LoadDefinitions();
        MacroDefinition? macro = macros.FirstOrDefault(m =>
            string.Equals(m.Id.Trim(), macroId.Trim(), StringComparison.OrdinalIgnoreCase));

        if (macro is null)
        {
            return new MacroResultMessage
            {
                MacroId = macroId,
                Success = false,
                Message = $"Macro '{macroId}' no encontrada en macros.json."
            };
        }

        if (string.IsNullOrWhiteSpace(macro.Command))
        {
            return new MacroResultMessage
            {
                MacroId = macro.Id,
                Success = false,
                Message = $"La macro '{macro.Label}' no tiene un comando configurado."
            };
        }

        try
        {
            ProcessStartInfo psi = BuildProcessStartInfo(macro);
            Process.Start(psi);

            return new MacroResultMessage
            {
                MacroId = macro.Id,
                Success = true,
                Message = $"Macro '{macro.Label}' ejecutada correctamente."
            };
        }
        catch (Exception ex)
        {
            return new MacroResultMessage
            {
                MacroId = macro.Id,
                Success = false,
                Message = $"Error al ejecutar '{macro.Label}': {ex.Message}"
            };
        }
    }

    private static ProcessStartInfo BuildProcessStartInfo(MacroDefinition macro)
    {
        string rawCommand = Environment.ExpandEnvironmentVariables(macro.Command.Trim());
        string rawArgs = Environment.ExpandEnvironmentVariables(macro.Arguments?.Trim() ?? string.Empty);
        string resolvedPath = ResolveCommandPath(rawCommand);
        string ext = Path.GetExtension(resolvedPath).ToLowerInvariant();

        string workingDir = string.IsNullOrWhiteSpace(macro.WorkingDirectory)
            ? AppContext.BaseDirectory
            : Environment.ExpandEnvironmentVariables(macro.WorkingDirectory.Trim());

        if (!Directory.Exists(workingDir))
        {
            workingDir = AppContext.BaseDirectory;
        }

        if (ext == ".ps1")
        {
            string extraArgs = string.IsNullOrEmpty(rawArgs) ? string.Empty : $" {rawArgs}";
            return new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{resolvedPath}\"{extraArgs}",
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
        }

        if (ext is ".bat" or ".cmd")
        {
            string extraArgs = string.IsNullOrEmpty(rawArgs) ? string.Empty : $" {rawArgs}";
            return new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{resolvedPath}\"{extraArgs}\"",
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
        }

        return new ProcessStartInfo
        {
            FileName = resolvedPath,
            Arguments = rawArgs,
            WorkingDirectory = workingDir,
            UseShellExecute = true
        };
    }

    private static string ResolveCommandPath(string command)
    {
        if (Path.IsPathRooted(command))
        {
            return command;
        }

        string candidateInAppDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, command));
        if (File.Exists(candidateInAppDir))
        {
            return candidateInAppDir;
        }

        return command;
    }

    private IReadOnlyList<MacroDefinition> LoadDefinitions()
    {
        if (!File.Exists(_macrosPath))
        {
            EnsureDefaultMacrosExist();
        }

        try
        {
            string json = File.ReadAllText(_macrosPath);
            List<MacroDefinition>? list = JsonSerializer.Deserialize<List<MacroDefinition>>(json, JsonOptions);
            return list ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void EnsureDefaultMacrosExist()
    {
        if (File.Exists(_macrosPath))
        {
            return;
        }

        List<MacroDefinition> defaults =
        [
            new MacroDefinition
            {
                Id = "calc",
                Label = "Calculadora",
                Icon = "calculate",
                ColorHex = "#00E5FF",
                Command = "calc.exe"
            },
            new MacroDefinition
            {
                Id = "notepad",
                Label = "Bloc de notas",
                Icon = "description",
                ColorHex = "#69F0AE",
                Command = "notepad.exe"
            },
            new MacroDefinition
            {
                Id = "explorer",
                Label = "Explorador",
                Icon = "folder",
                ColorHex = "#FFD740",
                Command = "explorer.exe"
            }
        ];

        try
        {
            File.WriteAllText(_macrosPath, JsonSerializer.Serialize(defaults, JsonOptions));
        }
        catch
        {
            // Ignore write errors on read-only paths
        }
    }
}
