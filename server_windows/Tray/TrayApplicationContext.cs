using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PcControlServer.Models;
using PcControlServer.Services;

namespace PcControlServer.Tray;

public sealed class TrayApplicationContext : ApplicationContext
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "PCControlHub";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly WebApplication _webApp;
    private readonly ConfigProvider _configProvider;
    private readonly MacroService _macroService;
    private readonly WebSocketConnectionManager _wsManager;
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _customIcon;
    private readonly ToolStripMenuItem _startupMenuItem;
    private Form? _infoDialog;
    private bool _isExiting;

    public TrayApplicationContext(
        WebApplication webApp,
        ConfigProvider configProvider,
        MacroService macroService,
        WebSocketConnectionManager wsManager)
    {
        _webApp = webApp;
        _configProvider = configProvider;
        _macroService = macroService;
        _wsManager = wsManager;

        _customIcon = CreateHubIcon();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Ver IP local y Token", null, (_, _) => ShowConnectionInfoDialog());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Abrir carpeta de archivos recibidos", null, (_, _) => OpenUploadDirectory());
        menu.Items.Add("Abrir config.json", null, (_, _) => OpenFileInEditor(_configProvider.ConfigFilePath));
        menu.Items.Add("Abrir macros.json", null, (_, _) => OpenFileInEditor(_macroService.MacrosFilePath));
        menu.Items.Add(new ToolStripSeparator());

        _startupMenuItem = new ToolStripMenuItem("Iniciar automáticamente con Windows", null, (_, _) => ToggleStartupWithWindows())
        {
            Checked = IsStartupEnabled()
        };
        menu.Items.Add(_startupMenuItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, async (_, _) => await ExitServerAsync());

        menu.Opening += (_, _) =>
        {
            _startupMenuItem.Checked = IsStartupEnabled();
        };

        int port = _configProvider.Current.Port;
        _notifyIcon = new NotifyIcon
        {
            Icon = _customIcon,
            Text = $"PC Control Hub (Puerto {port})",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowConnectionInfoDialog();

        string primaryIp = GetLocalIPv4Addresses().FirstOrDefault() ?? "0.0.0.0";
        _notifyIcon.ShowBalloonTip(
            3000,
            "PC Control Hub activo",
            $"Escuchando en {primaryIp}:{port}. Doble clic en el ícono para ver IP y Token.",
            ToolTipIcon.Info);
    }

    private void ShowConnectionInfoDialog()
    {
        if (_infoDialog is { IsDisposed: false })
        {
            _infoDialog.Activate();
            return;
        }

        IReadOnlyList<string> ips = GetLocalIPv4Addresses();
        string ipList = ips.Count > 0 ? string.Join(", ", ips) : "Sin red LAN detectada";
        int port = _configProvider.Current.Port;
        string token = _configProvider.Current.AuthToken;
        int connected = _wsManager.ConnectedCount;

        var form = new Form
        {
            Text = "PC Control Hub — Datos de Conexión LAN",
            Size = new Size(470, 310),
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = Color.FromArgb(18, 20, 26),
            ForeColor = Color.FromArgb(235, 240, 248),
            Icon = _customIcon
        };

        var titleLabel = new Label
        {
            Text = "Servidor Windows 10 Pro en ejecución",
            Font = new Font("Segoe UI Semibold", 11.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0, 229, 255),
            Location = new Point(20, 18),
            AutoSize = true
        };

        string summary =
            $"Host:        {Environment.MachineName}\r\n" +
            $"IP Local:    {ipList}\r\n" +
            $"Puerto:      {port}\r\n" +
            $"Token:       {token}\r\n" +
            $"Clientes WS: {connected} conectado(s)";

        var detailsBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            Text = summary,
            Font = new Font("Consolas", 10f),
            BackColor = Color.FromArgb(28, 32, 42),
            ForeColor = Color.FromArgb(240, 244, 250),
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(20, 52),
            Size = new Size(414, 138)
        };
        detailsBox.SelectionStart = 0;
        detailsBox.SelectionLength = 0;

        var copyBtn = new Button
        {
            Text = "Copiar Token",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 184, 212),
            ForeColor = Color.FromArgb(12, 16, 20),
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            Location = new Point(20, 208),
            Size = new Size(195, 38)
        };
        copyBtn.FlatAppearance.BorderSize = 0;
        copyBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(token);
                copyBtn.Text = "¡Token copiado!";
            }
            catch
            {
                // Ignore clipboard lock
            }
        };

        var closeBtn = new Button
        {
            Text = "Cerrar",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(44, 50, 64),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9.5f),
            Location = new Point(239, 208),
            Size = new Size(195, 38)
        };
        closeBtn.FlatAppearance.BorderSize = 0;
        closeBtn.Click += (_, _) => form.Close();

        form.Controls.Add(titleLabel);
        form.Controls.Add(detailsBox);
        form.Controls.Add(copyBtn);
        form.Controls.Add(closeBtn);

        _infoDialog = form;
        form.Show();
    }

    private void OpenUploadDirectory()
    {
        try
        {
            string dir = _configProvider.GetResolvedUploadDirectory();
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{dir}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"No se pudo abrir la carpeta de archivos recibidos:\n{ex.Message}",
                "PC Control Hub",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private static void OpenFileInEditor(string filePath)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "notepad.exe",
                Arguments = $"\"{filePath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"No se pudo abrir el archivo '{filePath}':\n{ex.Message}",
                "PC Control Hub",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void ToggleStartupWithWindows()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key is null)
            {
                return;
            }

            if (IsStartupEnabled())
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
                _startupMenuItem.Checked = false;
                _notifyIcon.ShowBalloonTip(
                    2000,
                    "Inicio automático desactivado",
                    "PC Control Hub ya no se iniciará automáticamente con Windows.",
                    ToolTipIcon.Info);
            }
            else
            {
                string exePath = Environment.ProcessPath
                    ?? Path.Combine(AppContext.BaseDirectory, "PcControlServer.exe");
                key.SetValue(RunValueName, $"\"{exePath}\"", RegistryValueKind.String);
                _startupMenuItem.Checked = true;
                _notifyIcon.ShowBalloonTip(
                    2000,
                    "Inicio automático activado",
                    "PC Control Hub se ejecutará automáticamente al iniciar sesión en Windows.",
                    ToolTipIcon.Info);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"No se pudo actualizar el registro de inicio de Windows:\n{ex.Message}",
                "PC Control Hub",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private static bool IsStartupEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            string? val = key?.GetValue(RunValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    private static IReadOnlyList<string> GetLocalIPv4Addresses()
    {
        List<string> results = [];
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                foreach (UnicastIPAddressInformation ip in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string addr = ip.Address.ToString();
                        if (!addr.StartsWith("169.254.", StringComparison.Ordinal))
                        {
                            results.Add(addr);
                        }
                    }
                }
            }
        }
        catch
        {
            // Fallback empty
        }

        return results;
    }

    private async Task ExitServerAsync()
    {
        if (_isExiting)
        {
            return;
        }
        _isExiting = true;

        _notifyIcon.Visible = false;
        _infoDialog?.Close();

        try
        {
            await _wsManager.CloseAllAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await _webApp.StopAsync(cts.Token);
            await _webApp.DisposeAsync();
        }
        catch
        {
            // Ignore shutdown errors
        }
        finally
        {
            _notifyIcon.Dispose();
            _customIcon.Dispose();
            ExitThread();
        }
    }

    private static Icon CreateHubIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(18, 24, 34));
            using var borderPen = new Pen(Color.FromArgb(0, 229, 255), 2.4f);
            using var accentBrush = new SolidBrush(Color.FromArgb(0, 229, 255));

            g.FillEllipse(bgBrush, 2, 2, 28, 28);
            g.DrawEllipse(borderPen, 2, 2, 28, 28);

            // Stylized monitor + dot inside icon
            g.DrawRectangle(borderPen, 8, 9, 16, 11);
            g.FillEllipse(accentBrush, 14, 12, 4, 4);
            g.DrawLine(borderPen, 12, 23, 20, 23);
            g.DrawLine(borderPen, 16, 20, 16, 23);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using Icon temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
