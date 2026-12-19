using System.Runtime.InteropServices;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class ClipboardService : IDisposable
{
    private sealed class ClipboardListenerWindow : Form
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        private readonly Action _onClipboardChanged;
        private bool _listenerRegistered;

        public ClipboardListenerWindow(Action onClipboardChanged)
        {
            _onClipboardChanged = onClipboardChanged;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Minimized;
            Opacity = 0;
            Width = 1;
            Height = 1;
            CreateHandle();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOOLWINDOW = 0x00000080;
                const int WS_EX_NOACTIVATE = 0x08000000;
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _listenerRegistered = AddClipboardFormatListener(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_listenerRegistered)
            {
                RemoveClipboardFormatListener(Handle);
                _listenerRegistered = false;
            }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                _onClipboardChanged();
            }
            base.WndProc(ref m);
        }
    }

    private readonly WebSocketConnectionManager _wsManager;
    private ClipboardListenerWindow? _staWindow;
    private string _lastKnownText = string.Empty;
    private bool _disposed;

    public ClipboardService(WebSocketConnectionManager wsManager)
    {
        _wsManager = wsManager;
    }

    /// <summary>
    /// Must be invoked once on the main WinForms [STAThread] before processing requests.
    /// </summary>
    public void AttachStaThread()
    {
        if (_staWindow is not null)
        {
            return;
        }

        _staWindow = new ClipboardListenerWindow(OnWindowsClipboardUpdated);
        _lastKnownText = ReadClipboardOnSta();
    }

    public Task<string> GetTextAsync()
    {
        if (_staWindow is null || _staWindow.IsDisposed)
        {
            return Task.FromResult(string.Empty);
        }

        if (!_staWindow.InvokeRequired)
        {
            return Task.FromResult(ReadClipboardOnSta());
        }

        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _staWindow.BeginInvoke(new Action(() =>
            {
                try
                {
                    tcs.TrySetResult(ReadClipboardOnSta());
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }));
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }

        return tcs.Task;
    }

    public async Task<bool> SetTextAsync(string text)
    {
        if (_staWindow is null || _staWindow.IsDisposed)
        {
            return false;
        }

        string safeText = text ?? string.Empty;

        if (!_staWindow.InvokeRequired)
        {
            bool ok = WriteClipboardOnSta(safeText);
            if (ok)
            {
                await BroadcastClipboardUpdateAsync(safeText);
            }
            return ok;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _staWindow.BeginInvoke(new Action(() =>
            {
                bool ok = WriteClipboardOnSta(safeText);
                tcs.TrySetResult(ok);
            }));
        }
        catch
        {
            tcs.TrySetResult(false);
        }

        bool success = await tcs.Task;
        if (success)
        {
            await BroadcastClipboardUpdateAsync(safeText);
        }
        return success;
    }

    private string ReadClipboardOnSta()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                return Clipboard.GetText() ?? string.Empty;
            }
        }
        catch
        {
            // Clipboard may be momentarily locked by another Windows process
        }

        return string.Empty;
    }

    private bool WriteClipboardOnSta(string text)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (string.IsNullOrEmpty(text))
                {
                    Clipboard.Clear();
                }
                else
                {
                    Clipboard.SetDataObject(text, copy: true, retryTimes: 3, retryDelay: 40);
                }

                _lastKnownText = text;
                return true;
            }
            catch
            {
                Thread.Sleep(30);
            }
        }

        return false;
    }

    private void OnWindowsClipboardUpdated()
    {
        string current = ReadClipboardOnSta();
        if (string.Equals(current, _lastKnownText, StringComparison.Ordinal))
        {
            return;
        }

        _lastKnownText = current;
        if (_wsManager.HasConnectedClients)
        {
            _ = Task.Run(() => BroadcastClipboardUpdateAsync(current));
        }
    }

    private Task BroadcastClipboardUpdateAsync(string text)
    {
        if (!_wsManager.HasConnectedClients)
        {
            return Task.CompletedTask;
        }

        return _wsManager.BroadcastAsync(new ClipboardUpdateMessage
        {
            Text = text
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_staWindow is not null && !_staWindow.IsDisposed)
        {
            if (_staWindow.InvokeRequired)
            {
                try
                {
                    _staWindow.Invoke(new Action(() => _staWindow.Dispose()));
                }
                catch
                {
                    // Ignore during shutdown
                }
            }
            else
            {
                _staWindow.Dispose();
            }
        }
    }
}
