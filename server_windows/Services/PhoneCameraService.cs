using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace PcControlServer.Services;

public sealed class PhoneCameraService
{
    private const int MaxJpegFrameBytes = 4 * 1024 * 1024;

    private readonly VirtualCameraBridge _virtualCamera;
    private readonly object _stateLock = new();
    private readonly ConcurrentDictionary<string, Channel<byte[]>> _mjpegSubscribers = new();

    private byte[]? _latestFrame;
    private int _width = 1280;
    private int _height = 720;
    private int _rotationDegrees;
    private string _facing = "back";
    private int _currentFps;
    private bool _isActive;

    public event Action<byte[]>? FrameReceived;
    public event Action<bool>? StreamStateChanged;

    public bool IsActive { get { lock (_stateLock) return _isActive; } }
    public int Width { get { lock (_stateLock) return _width; } }
    public int Height { get { lock (_stateLock) return _height; } }
    public string Facing { get { lock (_stateLock) return _facing; } }
    public int CurrentFps { get { lock (_stateLock) return _currentFps; } }

    public PhoneCameraService(VirtualCameraBridge virtualCamera)
    {
        _virtualCamera = virtualCamera;
    }

    public byte[]? GetLatestFrameCopy()
    {
        lock (_stateLock)
        {
            if (_latestFrame is null) return null;
            byte[] copy = new byte[_latestFrame.Length];
            Buffer.BlockCopy(_latestFrame, 0, copy, 0, _latestFrame.Length);
            return copy;
        }
    }

    public async Task HandleCameraUploadAsync(WebSocket socket, int localMjpegPort, CancellationToken appStoppingToken)
    {
        SetActiveState(true);

        var fpsWatch = Stopwatch.StartNew();
        int framesInWindow = 0;

        // Single-slot conflated decode channel: always decodes the freshest frame, never builds up lag
        var decodeChannel = Channel.CreateBounded<(byte[] Jpeg, int Rotation, bool MirrorFront)>(
            new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = true
            });

        Task decodeWorker = Task.Run(async () =>
        {
            await foreach (var item in decodeChannel.Reader.ReadAllAsync(appStoppingToken))
            {
                try
                {
                    using var ms = new MemoryStream(item.Jpeg);
                    using var bmp = new Bitmap(ms);

                    RotateFlipType rf = ResolveRotateFlip(item.Rotation, item.MirrorFront);
                    if (rf != RotateFlipType.RotateNoneFlipNone)
                    {
                        bmp.RotateFlip(rf);
                    }

                    lock (_stateLock)
                    {
                        _width = bmp.Width;
                        _height = bmp.Height;
                    }

                    _virtualCamera.Publish(bmp);

                    // Only re-encode rotated bytes if an optional viewer/MJPEG subscriber is attached
                    bool needPreviewBytes = FrameReceived is not null || !_mjpegSubscribers.IsEmpty;
                    if (needPreviewBytes)
                    {
                        byte[] outBytes = item.Jpeg;
                        if (rf != RotateFlipType.RotateNoneFlipNone)
                        {
                            using var outMs = new MemoryStream(64 * 1024);
                            bmp.Save(outMs, System.Drawing.Imaging.ImageFormat.Jpeg);
                            outBytes = outMs.ToArray();
                        }

                        lock (_stateLock)
                        {
                            _latestFrame = outBytes;
                        }

                        foreach (var sub in _mjpegSubscribers.Values)
                        {
                            sub.Writer.TryWrite(outBytes);
                        }

                        FrameReceived?.Invoke(outBytes);
                    }
                    else
                    {
                        lock (_stateLock)
                        {
                            _latestFrame = item.Jpeg;
                        }
                    }
                }
                catch
                {
                    // Ignore malformed JPEG frame
                }
            }
        }, appStoppingToken);

        byte[] buffer = new byte[64 * 1024];
        using var frameStream = new MemoryStream(256 * 1024);

        try
        {
            string statusJson = JsonSerializer.Serialize(new
            {
                type = "camera_status",
                virtualCamera = VirtualCameraInstaller.FriendlyName,
                mjpegUrl = $"http://127.0.0.1:{localMjpegPort}/camera.mjpg"
            });
            await socket.SendAsync(
                Encoding.UTF8.GetBytes(statusJson),
                WebSocketMessageType.Text,
                endOfMessage: true,
                cancellationToken: appStoppingToken);

            while (socket.State == WebSocketState.Open && !appStoppingToken.IsCancellationRequested)
            {
                frameStream.SetLength(0);
                WebSocketReceiveResult result;

                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), appStoppingToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (frameStream.Length + result.Count > MaxJpegFrameBytes)
                    {
                        return;
                    }

                    frameStream.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Text && frameStream.Length > 0)
                {
                    string text = Encoding.UTF8.GetString(frameStream.GetBuffer(), 0, (int)frameStream.Length);
                    ParseCameraControl(text);
                }
                else if (result.MessageType == WebSocketMessageType.Binary && frameStream.Length > 4)
                {
                    byte[] jpeg = frameStream.ToArray();
                    int rot;
                    bool isFront;
                    lock (_stateLock)
                    {
                        rot = _rotationDegrees;
                        isFront = string.Equals(_facing, "front", StringComparison.OrdinalIgnoreCase);
                    }

                    decodeChannel.Writer.TryWrite((jpeg, rot, isFront));

                    framesInWindow++;
                    if (fpsWatch.ElapsedMilliseconds >= 1000)
                    {
                        lock (_stateLock)
                        {
                            _currentFps = framesInWindow;
                        }
                        framesInWindow = 0;
                        fpsWatch.Restart();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (WebSocketException)
        {
            // Client disconnected
        }
        finally
        {
            decodeChannel.Writer.TryComplete();
            try
            {
                await decodeWorker;
            }
            catch
            {
                // Ignore cancellation
            }

            _virtualCamera.MarkOffline();
            lock (_stateLock)
            {
                _currentFps = 0;
                _latestFrame = null;
            }
            SetActiveState(false);
        }
    }

    public async Task WriteMjpegStreamAsync(HttpContext context, CancellationToken ct)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.ContentType = "multipart/x-mixed-replace; boundary=frame";

        string subId = Guid.NewGuid().ToString("N");
        var channel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        _mjpegSubscribers[subId] = channel;
        try
        {
            byte[]? initial = GetLatestFrameCopy();
            if (initial is { Length: > 0 })
            {
                channel.Writer.TryWrite(initial);
            }

            await foreach (byte[] jpeg in channel.Reader.ReadAllAsync(ct))
            {
                string header =
                    $"--frame\r\nContent-Type: image/jpeg\r\nContent-Length: {jpeg.Length}\r\n\r\n";
                byte[] headerBytes = Encoding.ASCII.GetBytes(header);

                await context.Response.Body.WriteAsync(headerBytes, ct);
                await context.Response.Body.WriteAsync(jpeg, ct);
                await context.Response.Body.WriteAsync("\r\n"u8.ToArray(), ct);
                await context.Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Viewer closed stream
        }
        catch (IOException)
        {
            // Viewer disconnected
        }
        finally
        {
            _mjpegSubscribers.TryRemove(subId, out _);
            channel.Writer.TryComplete();
        }
    }

    private void ParseCameraControl(string jsonText)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonText);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            lock (_stateLock)
            {
                if (root.TryGetProperty("width", out var w) && w.TryGetInt32(out int wi) && wi > 0)
                    _width = wi;
                if (root.TryGetProperty("height", out var h) && h.TryGetInt32(out int hi) && hi > 0)
                    _height = hi;
                if (root.TryGetProperty("rotation", out var r) && r.TryGetInt32(out int ri))
                    _rotationDegrees = ((ri % 360) + 360) % 360;
                if (root.TryGetProperty("facing", out var f) && f.ValueKind == JsonValueKind.String)
                    _facing = f.GetString() ?? "back";
            }
        }
        catch
        {
            // Ignore malformed metadata
        }
    }

    private static RotateFlipType ResolveRotateFlip(int degrees, bool mirrorFront)
    {
        int norm = ((degrees % 360) + 360) % 360;
        if (!mirrorFront)
        {
            return norm switch
            {
                90 => RotateFlipType.Rotate90FlipNone,
                180 => RotateFlipType.Rotate180FlipNone,
                270 => RotateFlipType.Rotate270FlipNone,
                _ => RotateFlipType.RotateNoneFlipNone
            };
        }

        return norm switch
        {
            90 => RotateFlipType.Rotate90FlipX,
            180 => RotateFlipType.Rotate180FlipX,
            270 => RotateFlipType.Rotate270FlipX,
            _ => RotateFlipType.RotateNoneFlipX
        };
    }

    private void SetActiveState(bool active)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _isActive != active;
            _isActive = active;
        }
        if (changed)
        {
            StreamStateChanged?.Invoke(active);
        }
    }
}
