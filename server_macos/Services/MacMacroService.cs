using System.Diagnostics;
using System.Text.Json;
using MacControlServer.Models;

namespace MacControlServer.Services;

public sealed class MacMacroService
{
    private readonly string _macrosPath;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public MacMacroService()
    {
        _macrosPath = Path.Combine(AppContext.BaseDirectory, "macros.json");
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
                Message = $"Macro '{macro.Label}' ejecutada en macOS."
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
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string rawCmd = macro.Command.Trim();
        if (rawCmd.StartsWith("~/", StringComparison.Ordinal))
        {
            rawCmd = Path.Combine(home, rawCmd[2..]);
        }
        rawCmd = Environment.ExpandEnvironmentVariables(rawCmd);

        string rawArgs = Environment.ExpandEnvironmentVariables(macro.Arguments?.Trim() ?? string.Empty);
        string resolvedPath = ResolveCommandPath(rawCmd);
        string ext = Path.GetExtension(resolvedPath).ToLowerInvariant();

        string workingDir = string.IsNullOrWhiteSpace(macro.WorkingDirectory)
            ? AppContext.BaseDirectory
            : Environment.ExpandEnvironmentVariables(macro.WorkingDirectory.Trim());

        if (!Directory.Exists(workingDir))
        {
            workingDir = AppContext.BaseDirectory;
        }

        if (ext == ".sh")
        {
            string extra = string.IsNullOrEmpty(rawArgs) ? string.Empty : $" {rawArgs}";
            return new ProcessStartInfo
            {
                FileName = "/bin/bash",
                Arguments = $"\"{resolvedPath}\"{extra}",
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                CreateNoWindow = true
            };
        }

        if (ext is ".scpt" or ".applescript")
        {
            return new ProcessStartInfo
            {
                FileName = "/usr/bin/osascript",
                Arguments = $"\"{resolvedPath}\" {rawArgs}".Trim(),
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
            UseShellExecute = false,
            CreateNoWindow = true
        };
    }

    private static string ResolveCommandPath(string command)
    {
        if (Path.IsPathRooted(command))
        {
            return command;
        }

        string inAppDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, command));
        if (File.Exists(inAppDir))
        {
            return inAppDir;
        }

        return command;
    }

    private IReadOnlyList<MacroDefinition> LoadDefinitions()
    {
        if (!File.Exists(_macrosPath))
        {
            return [];
        }

        try
        {
            string json = File.ReadAllText(_macrosPath);
            return JsonSerializer.Deserialize<List<MacroDefinition>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }
}
