using PcControlServer.Models;
using PcControlServer.Services;

namespace PcControlServer.Tray;

public sealed class PhoneWebcamForm : Form
{
    private readonly PhoneCameraService _cameraService;
    private readonly PhoneMicService _micService;
    private readonly ConfigProvider _configProvider;
    private readonly int _mjpegPort;

    private readonly PictureBox _videoBox;
    private readonly Label _statusLabel;
    private readonly ProgressBar _micLevelBar;
    private readonly ComboBox _audioDeviceCombo;
    private readonly CheckBox _monitorAudioCheck;
    private readonly CheckBox _flipHorizontalCheck;
    private readonly Label _virtualCableHint;
    private readonly System.Windows.Forms.Timer _uiRefreshTimer;

    private List<AudioRenderDeviceOption> _audioDevices = [];
    private readonly object _pendingFrameLock = new();
    private byte[]? _pendingFrameBytes;
    private bool _isFlipHorizontal;
    private bool _suppressComboEvents;

    public PhoneWebcamForm(
        PhoneCameraService cameraService,
        PhoneMicService micService,
        ConfigProvider configProvider,
        int mjpegPort,
        Icon? appIcon)
    {
        _cameraService = cameraService;
        _micService = micService;
        _configProvider = configProvider;
        _mjpegPort = mjpegPort;

        Text = "PC Control Hub — Cámara y Micrófono del Celular";
        Size = new Size(880, 620);
        MinimumSize = new Size(680, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(14, 18, 25);
        ForeColor = Color.FromArgb(238, 242, 250);
        if (appIcon is not null) Icon = appIcon;

        var topPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            BackColor = Color.FromArgb(20, 26, 36),
            Padding = new Padding(12, 8, 12, 8)
        };

        _statusLabel = new Label
        {
            Text = "Esperando señal de cámara o micrófono desde tu celular...",
            Font = new Font("Segoe UI Semibold", 10f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0, 229, 255),
            Dock = DockStyle.Left,
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var copyUrlBtn = new Button
        {
            Text = $"Copiar URL MJPEG (OBS/VLC :{_mjpegPort})",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(30, 40, 56),
            ForeColor = Color.FromArgb(0, 229, 255),
            Font = new Font("Segoe UI Semibold", 8.5f, FontStyle.Bold),
            Dock = DockStyle.Right,
            Width = 235
        };
        copyUrlBtn.FlatAppearance.BorderColor = Color.FromArgb(0, 165, 195);
        copyUrlBtn.Click += (_, _) =>
        {
            try
            {
                string url = $"http://127.0.0.1:{_mjpegPort}/camera.mjpg";
                Clipboard.SetText(url);
                copyUrlBtn.Text = "¡URL copiada para OBS/VLC!";
            }
            catch
            {
                // Ignore clipboard lock
            }
        };

        topPanel.Controls.Add(_statusLabel);
        topPanel.Controls.Add(copyUrlBtn);

        _videoBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.Black
        };

        var bottomPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 116,
            BackColor = Color.FromArgb(20, 26, 36),
            Padding = new Padding(14, 10, 14, 10)
        };

        var micLabel = new Label
        {
            Text = "Nivel Micrófono Celular:",
            Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
            ForeColor = Color.FromArgb(200, 212, 228),
            Location = new Point(14, 12),
            AutoSize = true
        };

        _micLevelBar = new ProgressBar
        {
            Location = new Point(172, 12),
            Size = new Size(210, 18),
            Minimum = 0,
            Maximum = 100,
            Style = ProgressBarStyle.Continuous
        };

        _flipHorizontalCheck = new CheckBox
        {
            Text = "Efecto Espejo (Flip H)",
            ForeColor = Color.FromArgb(225, 232, 245),
            Location = new Point(400, 10),
            AutoSize = true
        };
        _flipHorizontalCheck.CheckedChanged += (_, _) => _isFlipHorizontal = _flipHorizontalCheck.Checked;

        var snapshotBtn = new Button
        {
            Text = "Guardar Foto",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 200, 225),
            ForeColor = Color.FromArgb(10, 16, 22),
            Font = new Font("Segoe UI Semibold", 8.8f, FontStyle.Bold),
            Location = new Point(575, 8),
            Size = new Size(118, 28)
        };
        snapshotBtn.FlatAppearance.BorderSize = 0;
        snapshotBtn.Click += (_, _) => SaveCurrentSnapshot();

        var outLabel = new Label
        {
            Text = "Salida de Audio Mic:",
            Font = new Font("Segoe UI Semibold", 9f, FontStyle.Bold),
            ForeColor = Color.FromArgb(200, 212, 228),
            Location = new Point(14, 46),
            AutoSize = true
        };

        _audioDeviceCombo = new ComboBox
        {
            Location = new Point(146, 43),
            Size = new Size(290, 24),
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(28, 35, 48),
            ForeColor = Color.White
        };
        _audioDeviceCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressComboEvents || _monitorAudioCheck is null) return;
            int idx = _audioDeviceCombo.SelectedIndex;
            if (idx >= 0 && idx < _audioDevices.Count)
            {
                AudioRenderDeviceOption chosen = _audioDevices[idx];
                bool enable = chosen.IsVirtualCable || _monitorAudioCheck.Checked;
                _monitorAudioCheck.Checked = enable;
                _micService.SelectOutputDevice(chosen.Id, enable);
            }
        };

        _monitorAudioCheck = new CheckBox
        {
            Text = "Activar salida de audio del micrófono",
            ForeColor = Color.FromArgb(225, 232, 245),
            Location = new Point(450, 45),
            AutoSize = true,
            Checked = _micService.PlaybackEnabled
        };
        _monitorAudioCheck.CheckedChanged += (_, _) =>
        {
            _micService.SetPlaybackEnabled(_monitorAudioCheck.Checked);
        };

        _virtualCableHint = new Label
        {
            Font = new Font("Segoe UI", 8.4f),
            ForeColor = Color.FromArgb(148, 163, 184),
            Location = new Point(14, 78),
            Size = new Size(830, 30)
        };

        bottomPanel.Controls.Add(micLabel);
        bottomPanel.Controls.Add(_micLevelBar);
        bottomPanel.Controls.Add(_flipHorizontalCheck);
        bottomPanel.Controls.Add(snapshotBtn);
        bottomPanel.Controls.Add(outLabel);
        bottomPanel.Controls.Add(_audioDeviceCombo);
        bottomPanel.Controls.Add(_monitorAudioCheck);
        bottomPanel.Controls.Add(_virtualCableHint);

        Controls.Add(_videoBox);
        Controls.Add(topPanel);
        Controls.Add(bottomPanel);

        PopulateAudioDevices();

        _cameraService.FrameReceived += OnCameraFrameReceived;

        _uiRefreshTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _uiRefreshTimer.Tick += (_, _) => RefreshUiTick();
        _uiRefreshTimer.Start();

        FormClosed += (_, _) =>
        {
            _uiRefreshTimer.Stop();
            _uiRefreshTimer.Dispose();
            _cameraService.FrameReceived -= OnCameraFrameReceived;
            _videoBox.Image?.Dispose();
        };
    }

    private void PopulateAudioDevices()
    {
        _suppressComboEvents = true;
        try
        {
            _audioDevices = _micService.GetOutputDevices().ToList();
            _audioDeviceCombo.Items.Clear();

            int selectedIdx = -1;
            for (int i = 0; i < _audioDevices.Count; i++)
            {
                AudioRenderDeviceOption dev = _audioDevices[i];
                string tag = dev.IsVirtualCable ? " [Virtual Cable - Mic Sistema]" : "";
                _audioDeviceCombo.Items.Add($"{dev.FriendlyName}{tag}");
                if (string.Equals(dev.Id, _micService.SelectedDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIdx = i;
                }
            }

            if (selectedIdx >= 0)
            {
                _audioDeviceCombo.SelectedIndex = selectedIdx;
            }
            else if (_audioDeviceCombo.Items.Count > 0)
            {
                _audioDeviceCombo.SelectedIndex = 0;
            }

            _monitorAudioCheck.Checked = _micService.PlaybackEnabled;
            _virtualCableHint.Text = _micService.IsVirtualCableSelected
                ? "Cable virtual detectado: el micrófono del celular está enrutado a tu Micrófono Virtual de Windows (listo para Zoom/Meet/Discord)."
                : "Tip: Para usar el micrófono en Zoom/Discord/Meet sin eco, instala VB-Audio Virtual Cable (gratuito) y selecciona 'CABLE Input' arriba; para OBS usa la URL MJPEG.";
        }
        finally
        {
            _suppressComboEvents = false;
        }
    }

    private void OnCameraFrameReceived(byte[] jpegBytes)
    {
        lock (_pendingFrameLock)
        {
            _pendingFrameBytes = jpegBytes;
        }
    }

    private void RefreshUiTick()
    {
        // Update live status bar & VU meter
        bool camOn = _cameraService.IsActive;
        bool micOn = _micService.IsActive;

        string camText = camOn
            ? $"Cámara ACTIVA ({_cameraService.Width}x{_cameraService.Height} • {_cameraService.CurrentFps} FPS • {_cameraService.Facing})"
            : "Cámara inactiva";
        string micText = micOn ? "Micrófono ACTIVO" : "Micrófono inactivo";
        _statusLabel.Text = $"{camText}   |   {micText}";

        int levelPct = (int)Math.Round(Math.Clamp(_micService.CurrentLevel * 100f, 0f, 100f));
        _micLevelBar.Value = levelPct;

        byte[]? frameToDraw;
        lock (_pendingFrameLock)
        {
            frameToDraw = _pendingFrameBytes;
            _pendingFrameBytes = null;
        }

        if (frameToDraw is { Length: > 0 })
        {
            try
            {
                using var ms = new MemoryStream(frameToDraw);
                using var decoded = Image.FromStream(ms);
                var bmp = new Bitmap(decoded);
                if (_isFlipHorizontal)
                {
                    bmp.RotateFlip(RotateFlipType.RotateNoneFlipX);
                }

                Image? old = _videoBox.Image;
                _videoBox.Image = bmp;
                old?.Dispose();
            }
            catch
            {
                // Ignore corrupted JPEG frame
            }
        }
        else if (!camOn && _videoBox.Image is not null)
        {
            Image? old = _videoBox.Image;
            _videoBox.Image = null;
            old?.Dispose();
        }
    }

    private void SaveCurrentSnapshot()
    {
        byte[]? latest = _cameraService.GetLatestFrameCopy();
        if (latest is null || latest.Length == 0)
        {
            MessageBox.Show("No hay imagen activa de la cámara todavía.", "PC Control Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            string dir = _configProvider.GetResolvedUploadDirectory();
            string fileName = $"Webcam_{DateTime.Now:yyyyMMdd_HHmmss}.jpg";
            string fullPath = Path.Combine(dir, fileName);
            File.WriteAllBytes(fullPath, latest);
            MessageBox.Show($"Foto guardada en:\n{fullPath}", "PC Control Hub", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"No se pudo guardar la foto:\n{ex.Message}", "PC Control Hub", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
