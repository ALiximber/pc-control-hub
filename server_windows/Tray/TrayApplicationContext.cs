using System.Diagnostics;
using System.Drawing.Drawing2D;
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
    private readonly PairingService _pairingService;
    private readonly TlsCertificateManager _tlsManager;
    private readonly PhoneCameraService _cameraService;
    private readonly PhoneMicService _micService;
    private readonly int _mjpegPort;
    private readonly WebSocketConnectionManager _wsManager;
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _customIcon;
    private readonly ToolStripMenuItem _startupMenuItem;
    private readonly Control _uiMarshaller;
    private Form? _qrDialog;
    private PhoneWebcamForm? _webcamForm;
    private bool _isExiting;

    public TrayApplicationContext(
        WebApplication webApp,
        ConfigProvider configProvider,
        PairingService pairingService,
        TlsCertificateManager tlsManager,
        PhoneCameraService cameraService,
        PhoneMicService micService,
        int mjpegPort,
        WebSocketConnectionManager wsManager)
    {
        _webApp = webApp;
        _configProvider = configProvider;
        _pairingService = pairingService;
        _tlsManager = tlsManager;
        _cameraService = cameraService;
        _micService = micService;
        _mjpegPort = mjpegPort;
        _wsManager = wsManager;

        _uiMarshaller = new Control();
        _ = _uiMarshaller.Handle; // Force handle creation on STA UI thread

        _pairingService.ApprovalPromptHandler = PromptDeviceApprovalOnUiThreadAsync;
        _cameraService.StreamStateChanged += OnPhoneCameraOrMicStarted;
        _micService.MicStateChanged += OnPhoneCameraOrMicStarted;

        _customIcon = CreateHubIcon();

        var menu = new ContextMenuStrip();
        var qrItem = new ToolStripMenuItem("Emparejar Celular con Código QR", null, (_, _) => ShowQrPairingDialog())
        {
            Font = new Font(SystemFonts.MenuFont ?? new Font("Segoe UI", 9f), FontStyle.Bold)
        };
        menu.Items.Add(qrItem);
        menu.Items.Add("Ver Cámara y Micrófono del Celular", null, (_, _) => ShowPhoneWebcamWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Abrir carpeta de archivos recibidos", null, (_, _) => OpenUploadDirectory());
        menu.Items.Add("Abrir config.json", null, (_, _) => OpenFileInEditor(_configProvider.ConfigFilePath));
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
        string schemeLabel = _configProvider.Current.UseTls ? "HTTPS/WSS" : "HTTP/WS";
        _notifyIcon = new NotifyIcon
        {
            Icon = _customIcon,
            Text = $"PC Control Hub v2.0 ({schemeLabel} :{port})",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowQrPairingDialog();

        string primaryIp = TlsCertificateManager.GetLocalIPv4Addresses()
            .Select(ip => ip.ToString())
            .FirstOrDefault() ?? "0.0.0.0";

        _notifyIcon.ShowBalloonTip(
            3200,
            "PC Control Hub v2.0 activo",
            $"Cifrado {schemeLabel} en {primaryIp}:{port}. Doble clic en el ícono para emparejar con QR.",
            ToolTipIcon.Info);
    }

    private void OnPhoneCameraOrMicStarted(bool isActive)
    {
        if (!isActive || _uiMarshaller.IsDisposed) return;
        _uiMarshaller.BeginInvoke(ShowPhoneWebcamWindow);
    }

    private void ShowPhoneWebcamWindow()
    {
        if (_webcamForm is { IsDisposed: false })
        {
            if (_webcamForm.WindowState == FormWindowState.Minimized)
            {
                _webcamForm.WindowState = FormWindowState.Normal;
            }
            _webcamForm.Activate();
            return;
        }

        _webcamForm = new PhoneWebcamForm(
            _cameraService,
            _micService,
            _configProvider,
            _mjpegPort,
            _customIcon);
        _webcamForm.Show();
    }

    private Task<bool> PromptDeviceApprovalOnUiThreadAsync(string deviceId, string deviceDisplayLabel)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        if (_uiMarshaller.IsDisposed)
        {
            tcs.TrySetResult(false);
            return tcs.Task;
        }

        _uiMarshaller.BeginInvoke(() =>
        {
            try
            {
                bool result = ShowTopMostApprovalDialog(deviceDisplayLabel);
                tcs.TrySetResult(result);
            }
            catch
            {
                tcs.TrySetResult(false);
            }
        });

        return tcs.Task;
    }

    private bool ShowTopMostApprovalDialog(string deviceDisplayLabel)
    {
        using var dialog = new Form
        {
            Text = "PC Control Hub — Nuevo Dispositivo Detectado",
            Size = new Size(460, 240),
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            TopMost = true,
            ShowInTaskbar = true,
            BackColor = Color.FromArgb(18, 22, 30),
            ForeColor = Color.FromArgb(238, 242, 250),
            Icon = _customIcon
        };

        var header = new Label
        {
            Text = "¿Permitir control remoto desde este celular?",
            Font = new Font("Segoe UI Semibold", 11.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0, 229, 255),
            Location = new Point(22, 18),
            AutoSize = true
        };

        var body = new Label
        {
            Text = $"Dispositivo: {deviceDisplayLabel}\r\n\r\n" +
                   "Si pulsas Permitir, este teléfono recibirá una llave criptográfica única para controlar este PC en tu red Wi-Fi.",
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = Color.FromArgb(215, 222, 234),
            Location = new Point(22, 52),
            Size = new Size(405, 82)
        };

        bool approved = false;
        int remainingSec = 45;

        var blockBtn = new Button
        {
            Text = "Bloquear (45s)",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(56, 36, 42),
            ForeColor = Color.FromArgb(255, 110, 110),
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            Location = new Point(22, 146),
            Size = new Size(192, 40)
        };
        blockBtn.FlatAppearance.BorderColor = Color.FromArgb(255, 90, 90);
        blockBtn.Click += (_, _) =>
        {
            approved = false;
            dialog.Close();
        };

        var allowBtn = new Button
        {
            Text = "Permitir Acceso",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 210, 235),
            ForeColor = Color.FromArgb(10, 16, 22),
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            Location = new Point(234, 146),
            Size = new Size(192, 40)
        };
        allowBtn.FlatAppearance.BorderSize = 0;
        allowBtn.Click += (_, _) =>
        {
            approved = true;
            dialog.Close();
        };

        using var countdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        countdownTimer.Tick += (_, _) =>
        {
            remainingSec--;
            if (remainingSec <= 0)
            {
                countdownTimer.Stop();
                approved = false;
                dialog.Close();
            }
            else
            {
                blockBtn.Text = $"Bloquear ({remainingSec}s)";
            }
        };

        dialog.Controls.Add(header);
        dialog.Controls.Add(body);
        dialog.Controls.Add(blockBtn);
        dialog.Controls.Add(allowBtn);
        dialog.AcceptButton = allowBtn;
        dialog.CancelButton = blockBtn;

        System.Media.SystemSounds.Exclamation.Play();
        countdownTimer.Start();
        dialog.ShowDialog();
        countdownTimer.Stop();

        return approved;
    }

    private void ShowQrPairingDialog()
    {
        if (_qrDialog is { IsDisposed: false })
        {
            _qrDialog.Activate();
            return;
        }

        IReadOnlyList<string> ips = TlsCertificateManager.GetLocalIPv4Addresses()
            .Select(ip => ip.ToString())
            .ToList();
        string ipList = ips.Count > 0 ? string.Join(", ", ips) : "Sin red LAN detectada";
        int port = _configProvider.Current.Port;
        bool tls = _configProvider.Current.UseTls;
        string fpShort = tls && _tlsManager.Sha256Fingerprint.Length >= 16
            ? $"{_tlsManager.Sha256Fingerprint[..8]}...{_tlsManager.Sha256Fingerprint[^8..]}"
            : "Desactivado";

        var form = new Form
        {
            Text = "PC Control Hub v2.0 — Emparejamiento QR y Seguridad",
            Size = new Size(680, 470),
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = Color.FromArgb(16, 20, 28),
            ForeColor = Color.FromArgb(238, 242, 250),
            Icon = _customIcon
        };

        var titleLabel = new Label
        {
            Text = "Escanea este código QR desde la pestaña Monitor en tu celular",
            Font = new Font("Segoe UI Semibold", 11.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0, 229, 255),
            Location = new Point(22, 16),
            AutoSize = true
        };

        var qrBox = new PictureBox
        {
            Location = new Point(22, 52),
            Size = new Size(256, 256),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(18, 22, 30),
            BorderStyle = BorderStyle.FixedSingle
        };

        void RefreshQrBitmap()
        {
            Image? oldImg = qrBox.Image;
            byte[] pngBytes = _pairingService.GenerateQrCodePngBytes(pixelsPerModule: 8);
            using var ms = new MemoryStream(pngBytes);
            qrBox.Image = new Bitmap(ms);
            oldImg?.Dispose();
        }

        RefreshQrBitmap();

        var rotateQrBtn = new Button
        {
            Text = "Nuevo Código QR",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(36, 44, 58),
            ForeColor = Color.FromArgb(0, 229, 255),
            Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
            Location = new Point(22, 318),
            Size = new Size(256, 34)
        };
        rotateQrBtn.FlatAppearance.BorderColor = Color.FromArgb(0, 160, 190);
        rotateQrBtn.Click += (_, _) =>
        {
            _pairingService.RotatePairCode();
            RefreshQrBitmap();
        };

        var copyMasterBtn = new Button
        {
            Text = "Copiar Token Manual",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(30, 36, 48),
            ForeColor = Color.FromArgb(210, 218, 230),
            Font = new Font("Segoe UI", 8.8f),
            Location = new Point(22, 360),
            Size = new Size(256, 32)
        };
        copyMasterBtn.FlatAppearance.BorderColor = Color.FromArgb(62, 72, 92);
        copyMasterBtn.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(_pairingService.MasterToken);
                copyMasterBtn.Text = "¡Token copiado al portapapeles!";
            }
            catch
            {
                // Ignore clipboard lock
            }
        };

        string infoSummary =
            $"Equipo     : {Environment.MachineName}\r\n" +
            $"IP Local   : {ipList}\r\n" +
            $"Puerto     : {port} ({(tls ? "HTTPS / WSS TLS" : "HTTP / WS")})\r\n" +
            $"Huella TLS : {fpShort}\r\n" +
            $"Sesiones   : {_wsManager.ConnectedCount} activa(s)";

        var detailsBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            Text = infoSummary,
            Font = new Font("Consolas", 9.5f),
            BackColor = Color.FromArgb(25, 30, 40),
            ForeColor = Color.FromArgb(235, 240, 248),
            BorderStyle = BorderStyle.FixedSingle,
            Location = new Point(298, 52),
            Size = new Size(344, 108)
        };
        detailsBox.SelectionStart = 0;
        detailsBox.SelectionLength = 0;

        var devicesLabel = new Label
        {
            Text = "Celulares Autorizados:",
            Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(190, 202, 220),
            Location = new Point(298, 170),
            AutoSize = true
        };

        var devicesList = new ListBox
        {
            Location = new Point(298, 194),
            Size = new Size(344, 158),
            BackColor = Color.FromArgb(25, 30, 40),
            ForeColor = Color.FromArgb(235, 240, 248),
            Font = new Font("Segoe UI", 9.2f),
            BorderStyle = BorderStyle.FixedSingle
        };

        List<TrustedDeviceRecord> currentRecords = [];
        void ReloadDevicesList()
        {
            if (devicesList.IsDisposed) return;
            currentRecords = _pairingService.GetTrustedDevices().ToList();
            devicesList.Items.Clear();
            if (currentRecords.Count == 0)
            {
                devicesList.Items.Add("(Ningún celular vinculado aún — escanea el QR)");
            }
            else
            {
                foreach (TrustedDeviceRecord rec in currentRecords)
                {
                    devicesList.Items.Add($"{rec.DeviceName}  •  {rec.LastSeenUtc.ToLocalTime():dd/MM HH:mm}");
                }
            }
        }

        ReloadDevicesList();

        void OnTrustedChanged()
        {
            if (!form.IsDisposed)
            {
                form.BeginInvoke(ReloadDevicesList);
            }
        }

        _pairingService.TrustedDevicesChanged += OnTrustedChanged;

        var revokeBtn = new Button
        {
            Text = "Revocar Seleccionado",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(56, 34, 40),
            ForeColor = Color.FromArgb(255, 120, 120),
            Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
            Location = new Point(298, 360),
            Size = new Size(168, 32)
        };
        revokeBtn.FlatAppearance.BorderColor = Color.FromArgb(140, 60, 70);
        revokeBtn.Click += (_, _) =>
        {
            int idx = devicesList.SelectedIndex;
            if (idx >= 0 && idx < currentRecords.Count)
            {
                _pairingService.RevokeDevice(currentRecords[idx].DeviceId);
                ReloadDevicesList();
            }
        };

        var closeBtn = new Button
        {
            Text = "Cerrar",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(44, 52, 68),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f),
            Location = new Point(474, 360),
            Size = new Size(168, 32)
        };
        closeBtn.FlatAppearance.BorderSize = 0;
        closeBtn.Click += (_, _) => form.Close();

        form.FormClosed += (_, _) =>
        {
            _pairingService.TrustedDevicesChanged -= OnTrustedChanged;
            qrBox.Image?.Dispose();
        };

        form.Controls.Add(titleLabel);
        form.Controls.Add(qrBox);
        form.Controls.Add(rotateQrBtn);
        form.Controls.Add(copyMasterBtn);
        form.Controls.Add(detailsBox);
        form.Controls.Add(devicesLabel);
        form.Controls.Add(devicesList);
        form.Controls.Add(revokeBtn);
        form.Controls.Add(closeBtn);

        _qrDialog = form;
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

    private async Task ExitServerAsync()
    {
        if (_isExiting)
        {
            return;
        }
        _isExiting = true;

        _notifyIcon.Visible = false;
        _cameraService.StreamStateChanged -= OnPhoneCameraOrMicStarted;
        _micService.MicStateChanged -= OnPhoneCameraOrMicStarted;
        _qrDialog?.Close();
        _webcamForm?.Close();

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
            _uiMarshaller.Dispose();
            _notifyIcon.Dispose();
            _customIcon.Dispose();
            _tlsManager.Dispose();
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
