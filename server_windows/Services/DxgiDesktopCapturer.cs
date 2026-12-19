using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace PcControlServer.Services;

public sealed class DxgiDesktopCapturer : IDisposable
{
    private const int CURSOR_SHOWING = 0x00000001;
    private const uint DI_NORMAL = 0x0003;
    private const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
    private const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
    private const int DXGI_ERROR_INVALID_CALL = unchecked((int)0x887A0001);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DrawIconEx(
        IntPtr hdc,
        int xLeft,
        int yTop,
        IntPtr hIcon,
        int cxWidth,
        int cyHeight,
        uint istepIfAniCur,
        IntPtr hbrFlickerFreeDraw,
        uint diFlags);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr hObject);

    private readonly int _monitorIndex;
    private IDXGIFactory1? _factory;
    private IDXGIAdapter1? _adapter;
    private IDXGIOutput1? _output1;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;

    private ID3D11Texture2D? _cleanDesktopTex;
    private ID3D11Texture2D? _compositedGdiTex;
    private ID3D11Texture2D? _nv12GpuTex;
    private ID3D11Texture2D? _nv12StagingTex;

    private ID3D11VideoDevice? _videoDevice;
    private ID3D11VideoContext? _videoContext;
    private ID3D11VideoProcessorEnumerator? _vpEnum;
    private ID3D11VideoProcessor? _videoProcessor;
    private ID3D11VideoProcessorOutputView? _vpOutputView;

    private Rectangle _desktopBounds;
    private bool _hasCapturedAtLeastOneFrame;
    private int _lastCursorX = int.MinValue;
    private int _lastCursorY = int.MinValue;
    private IntPtr _lastCursorHandle;

    public int SourceWidth { get; private set; }
    public int SourceHeight { get; private set; }
    public int OutputWidth { get; private set; }
    public int OutputHeight { get; private set; }
    public ID3D11Device? Device => _device;
    public ID3D11Texture2D? Nv12GpuTexture => _nv12GpuTex;

    public DxgiDesktopCapturer(int monitorIndex, int maxWidth)
    {
        _monitorIndex = monitorIndex;
        InitializePipeline(maxWidth);
    }

    private void InitializePipeline(int maxWidth)
    {
        _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();

        var (selectedAdapter, selectedOutput, bounds) = FindAdapterAndOutput(_factory, _monitorIndex);
        _adapter = selectedAdapter;
        _output1 = selectedOutput.QueryInterface<IDXGIOutput1>();
        selectedOutput.Dispose();
        _desktopBounds = bounds;

        SourceWidth = Math.Max(2, bounds.Width);
        SourceHeight = Math.Max(2, bounds.Height);

        int clampedMaxW = Math.Clamp(maxWidth, 480, 2560);
        int targetW = Math.Min(SourceWidth, clampedMaxW) & ~1;
        int targetH = ((int)Math.Round((double)SourceHeight * targetW / SourceWidth)) & ~1;
        OutputWidth = Math.Max(2, targetW);
        OutputHeight = Math.Max(2, targetH);

        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0];
        Result hr = D3D11.D3D11CreateDevice(
            _adapter,
            DriverType.Unknown,
            DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
            levels,
            out _device,
            out _,
            out _context);

        hr.CheckError();

        using (var multithread = _device!.QueryInterfaceOrNull<ID3D11Multithread>())
        {
            multithread?.SetMultithreadProtected(true);
        }

        _duplication = _output1.DuplicateOutput(_device);

        // Clean cache texture (pure desktop pixels without cursor)
        _cleanDesktopTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)SourceWidth,
            Height = (uint)SourceHeight,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource
        });

        // GDI-compatible texture for drawing live mouse cursor overlay in VRAM
        _compositedGdiTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)SourceWidth,
            Height = (uint)SourceHeight,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            MiscFlags = ResourceOptionFlags.GdiCompatible
        });

        // Hardware NV12 output texture (scaled + RGB->NV12 converted in GPU VideoProcessor)
        _nv12GpuTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)OutputWidth,
            Height = (uint)OutputHeight,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.NV12,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource
        });

        // CPU-readable staging NV12 texture for fast contiguous plane readback when needed
        _nv12StagingTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)OutputWidth,
            Height = (uint)OutputHeight,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.NV12,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read
        });

        InitializeVideoProcessor();
    }

    private void InitializeVideoProcessor()
    {
        _videoDevice = _device!.QueryInterface<ID3D11VideoDevice>();
        _videoContext = _context!.QueryInterface<ID3D11VideoContext>();

        var contentDesc = new VideoProcessorContentDescription
        {
            InputFrameFormat = VideoFrameFormat.Progressive,
            InputFrameRate = new Rational(60, 1),
            InputWidth = (uint)SourceWidth,
            InputHeight = (uint)SourceHeight,
            OutputFrameRate = new Rational(60, 1),
            OutputWidth = (uint)OutputWidth,
            OutputHeight = (uint)OutputHeight,
            Usage = VideoUsage.OptimalSpeed
        };

        _videoDevice.CreateVideoProcessorEnumerator(ref contentDesc, out _vpEnum).CheckError();
        _videoDevice.CreateVideoProcessor(_vpEnum, 0, out _videoProcessor).CheckError();

        var outViewDesc = new VideoProcessorOutputViewDescription
        {
            ViewDimension = VideoProcessorOutputViewDimension.Texture2D,
            Texture2D = new Texture2DVideoProcessorOutputView { MipSlice = 0 }
        };

        _videoDevice.CreateVideoProcessorOutputView(_nv12GpuTex!, _vpEnum, outViewDesc, out _vpOutputView).CheckError();
    }

    /// <summary>
    /// Captures the latest desktop frame + cursor in VRAM and converts to NV12 on GPU.
    /// Returns true if a frame (new or forced keepalive) is ready in Nv12GpuTexture.
    /// </summary>
    public bool TryCaptureToNv12(uint waitTimeoutMs, bool forceFrameEvenIfIdle, out bool accessLost)
    {
        accessLost = false;
        if (_duplication is null || _device is null || _context is null)
        {
            accessLost = true;
            return false;
        }

        bool desktopUpdated = false;
        IDXGIResource? desktopResource = null;

        try
        {
            Result hr = _duplication.AcquireNextFrame(waitTimeoutMs, out _, out desktopResource);
            if (hr.Success && desktopResource is not null)
            {
                using (var acquiredTex = desktopResource.QueryInterface<ID3D11Texture2D>())
                {
                    _context.CopyResource(_cleanDesktopTex!, acquiredTex);
                }
                _hasCapturedAtLeastOneFrame = true;
                desktopUpdated = true;
            }
            else if (hr.Code == DXGI_ERROR_WAIT_TIMEOUT)
            {
                desktopUpdated = false;
            }
            else if (hr.Code is DXGI_ERROR_ACCESS_LOST or DXGI_ERROR_INVALID_CALL)
            {
                accessLost = true;
                return false;
            }
        }
        catch (SharpGenException ex)
        {
            if (ex.ResultCode.Code is DXGI_ERROR_ACCESS_LOST or DXGI_ERROR_INVALID_CALL)
            {
                accessLost = true;
                return false;
            }
            if (ex.ResultCode.Code != DXGI_ERROR_WAIT_TIMEOUT)
            {
                return false;
            }
        }
        finally
        {
            if (desktopResource is not null)
            {
                desktopResource.Dispose();
                try
                {
                    _duplication.ReleaseFrame();
                }
                catch
                {
                    // Ignore release error on lost duplication
                }
            }
        }

        if (!_hasCapturedAtLeastOneFrame)
        {
            return false;
        }

        bool cursorMoved = CheckCursorChanged(out CURSORINFO cursorInfo, out bool cursorVisible);
        if (!desktopUpdated && !cursorMoved && !forceFrameEvenIfIdle)
        {
            return false;
        }

        // Composite clean desktop + live Windows cursor in VRAM
        _context.CopyResource(_compositedGdiTex!, _cleanDesktopTex!);
        if (cursorVisible)
        {
            DrawCursorOnGdiTexture(_compositedGdiTex!, cursorInfo);
        }

        // Hardware GPU scaling & BGRA -> NV12 color conversion
        var inViewDesc = new VideoProcessorInputViewDescription
        {
            FourCC = 0,
            ViewDimension = VideoProcessorInputViewDimension.Texture2D,
            Texture2D = new Texture2DVideoProcessorInputView { MipSlice = 0, ArraySlice = 0 }
        };

        _videoDevice!.CreateVideoProcessorInputView(_compositedGdiTex!, _vpEnum!, inViewDesc, out ID3D11VideoProcessorInputView inView).CheckError();
        try
        {
            var stream = new VideoProcessorStream
            {
                Enable = true,
                OutputIndex = 0,
                InputFrameOrField = 0,
                InputSurface = inView
            };
            _videoContext!.VideoProcessorBlt(_videoProcessor!, _vpOutputView!, 0, 1, [stream]);
        }
        finally
        {
            inView.Dispose();
        }

        return true;
    }

    public unsafe void CopyNv12ToBuffer(byte[] destination)
    {
        if (_context is null || _nv12GpuTex is null || _nv12StagingTex is null)
        {
            return;
        }

        _context.CopyResource(_nv12StagingTex, _nv12GpuTex);
        MappedSubresource mapped = _context.Map(_nv12StagingTex, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            int w = OutputWidth;
            int h = OutputHeight;
            int srcPitch = (int)mapped.RowPitch;
            byte* srcPtr = (byte*)mapped.DataPointer;

            fixed (byte* dstBase = destination)
            {
                // Plane Y (h rows of w bytes)
                for (int row = 0; row < h; row++)
                {
                    Buffer.MemoryCopy(srcPtr + row * srcPitch, dstBase + row * w, w, w);
                }

                // Plane UV interleaved (h/2 rows of w bytes)
                byte* srcUv = srcPtr + h * srcPitch;
                byte* dstUv = dstBase + w * h;
                int uvRows = h / 2;
                for (int row = 0; row < uvRows; row++)
                {
                    Buffer.MemoryCopy(srcUv + row * srcPitch, dstUv + row * w, w, w);
                }
            }
        }
        finally
        {
            _context.Unmap(_nv12StagingTex, 0);
        }
    }

    public bool TryRecreateDuplication()
    {
        try
        {
            _duplication?.Dispose();
            _duplication = null;
            if (_output1 is null || _device is null)
            {
                return false;
            }

            _duplication = _output1.DuplicateOutput(_device);
            _hasCapturedAtLeastOneFrame = false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool CheckCursorChanged(out CURSORINFO pci, out bool visible)
    {
        pci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref pci) || (pci.flags & CURSOR_SHOWING) == 0 || pci.hCursor == IntPtr.Zero)
        {
            visible = false;
            bool wasVisible = _lastCursorHandle != IntPtr.Zero;
            _lastCursorHandle = IntPtr.Zero;
            return wasVisible;
        }

        visible = true;
        bool changed = pci.ptScreenPos.X != _lastCursorX ||
                       pci.ptScreenPos.Y != _lastCursorY ||
                       pci.hCursor != _lastCursorHandle;

        _lastCursorX = pci.ptScreenPos.X;
        _lastCursorY = pci.ptScreenPos.Y;
        _lastCursorHandle = pci.hCursor;
        return changed;
    }

    private void DrawCursorOnGdiTexture(ID3D11Texture2D gdiTexture, CURSORINFO pci)
    {
        int hotspotX = 0;
        int hotspotY = 0;
        if (GetIconInfo(pci.hCursor, out ICONINFO iconInfo))
        {
            hotspotX = iconInfo.xHotspot;
            hotspotY = iconInfo.yHotspot;
            if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
            if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
        }

        int drawX = pci.ptScreenPos.X - _desktopBounds.Left - hotspotX;
        int drawY = pci.ptScreenPos.Y - _desktopBounds.Top - hotspotY;

        if (drawX < -64 || drawY < -64 || drawX > SourceWidth + 64 || drawY > SourceHeight + 64)
        {
            return;
        }

        using var surface1 = gdiTexture.QueryInterface<IDXGISurface1>();
        IntPtr hdc = surface1.GetDC(false);
        try
        {
            DrawIconEx(hdc, drawX, drawY, pci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
        }
        finally
        {
            surface1.ReleaseDC(null);
        }
    }

    private static (IDXGIAdapter1 Adapter, IDXGIOutput Output, Rectangle Bounds) FindAdapterAndOutput(
        IDXGIFactory1 factory,
        int requestedMonitorIndex)
    {
        Screen[] screens = Screen.AllScreens;
        Rectangle targetBounds = screens.Length > 0
            ? screens[requestedMonitorIndex >= 0 && requestedMonitorIndex < screens.Length ? requestedMonitorIndex : 0].Bounds
            : SystemInformation.VirtualScreen;

        IDXGIAdapter1? fallbackAdapter = null;
        IDXGIOutput? fallbackOutput = null;
        Rectangle fallbackBounds = Rectangle.Empty;

        for (uint a = 0; factory.EnumAdapters1(a, out IDXGIAdapter1? adapter).Success && adapter is not null; a++)
        {
            for (uint o = 0; adapter.EnumOutputs(o, out IDXGIOutput? output).Success && output is not null; o++)
            {
                var coords = output.Description.DesktopCoordinates;
                var rect = Rectangle.FromLTRB(coords.Left, coords.Top, coords.Right, coords.Bottom);

                if (fallbackOutput is null)
                {
                    fallbackAdapter = adapter;
                    fallbackOutput = output;
                    fallbackBounds = rect;
                }
                else if (rect == targetBounds)
                {
                    fallbackOutput.Dispose();
                    if (!ReferenceEquals(fallbackAdapter, adapter))
                    {
                        fallbackAdapter?.Dispose();
                    }
                    return (adapter, output, rect);
                }
                else
                {
                    output.Dispose();
                }
            }

            if (!ReferenceEquals(fallbackAdapter, adapter))
            {
                adapter.Dispose();
            }
        }

        if (fallbackAdapter is not null && fallbackOutput is not null)
        {
            return (fallbackAdapter, fallbackOutput, fallbackBounds);
        }

        throw new InvalidOperationException("No se encontró ninguna salida DXGI activa.");
    }

    public void Dispose()
    {
        _vpOutputView?.Dispose();
        _videoProcessor?.Dispose();
        _vpEnum?.Dispose();
        _videoContext?.Dispose();
        _videoDevice?.Dispose();

        _nv12StagingTex?.Dispose();
        _nv12GpuTex?.Dispose();
        _compositedGdiTex?.Dispose();
        _cleanDesktopTex?.Dispose();

        _duplication?.Dispose();
        _output1?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
        _adapter?.Dispose();
        _factory?.Dispose();
    }
}
