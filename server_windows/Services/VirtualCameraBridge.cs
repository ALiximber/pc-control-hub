using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PcControlServer.Services;

/// <summary>
/// Escribe los fotogramas decodificados de la cámara del celular en una memoria compartida con nombre
/// que lee el filtro DirectShow nativo "PC Control Hub Camera" (cámara virtual de Windows).
/// Formato: BGRA, filas de abajo hacia arriba, doble búfer (ver native/vcam/pchubcam.cpp).
/// </summary>
public sealed unsafe class VirtualCameraBridge : IDisposable
{
    private const string MapName = @"Local\PcControlHubVCam_Mem";
    private const int MaxW = 1920;
    private const int MaxH = 1080;
    private const int HeaderBytes = 256;
    private const long BufBytes = (long)MaxW * MaxH * 4;
    private const long TotalBytes = HeaderBytes + 2 * BufBytes;
    private const int Magic = 0x43484350; // 'PCHC'

    // Offsets de cabecera
    private const int OffMagic = 0;
    private const int OffVersion = 4;
    private const int OffMaxW = 8;
    private const int OffMaxH = 12;
    private const int OffActive = 16;
    private const int OffCounter = 20;
    private const int OffWidth0 = 24;
    private const int OffHeight0 = 28;
    private const int OffWidth1 = 32;
    private const int OffHeight1 = 36;
    private const int OffTick = 40;

    private IntPtr _hMap;
    private byte* _view;
    private readonly object _lock = new();

    public bool IsAvailable => _view != null;

    public VirtualCameraBridge()
    {
        TryOpen();
    }

    private void TryOpen()
    {
        IntPtr sd = Marshal.AllocHGlobal(64);
        try
        {
            if (!InitializeSecurityDescriptor(sd, 1) || !SetSecurityDescriptorDacl(sd, true, IntPtr.Zero, false))
            {
                return;
            }

            var sa = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = sd,
                bInheritHandle = false
            };

            _hMap = CreateFileMappingW(new IntPtr(-1), ref sa, 0x04 /* PAGE_READWRITE */,
                (uint)((ulong)TotalBytes >> 32), (uint)(TotalBytes & 0xFFFFFFFF), MapName);
            if (_hMap == IntPtr.Zero)
            {
                return;
            }

            _view = (byte*)MapViewOfFile(_hMap, 0xF001F /* FILE_MAP_ALL_ACCESS */, 0, 0, (UIntPtr)TotalBytes);
            if (_view == null)
            {
                CloseHandle(_hMap);
                _hMap = IntPtr.Zero;
                return;
            }

            if (*(int*)(_view + OffMagic) != Magic)
            {
                *(int*)(_view + OffVersion) = 1;
                *(int*)(_view + OffMaxW) = MaxW;
                *(int*)(_view + OffMaxH) = MaxH;
                *(long*)(_view + OffTick) = 0;
                *(int*)(_view + OffCounter) = 0;
                Thread.MemoryBarrier();
                *(int*)(_view + OffMagic) = Magic;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(sd);
        }
    }

    /// <summary>Copia el bitmap al búfer inactivo y lo publica de forma atómica.</summary>
    public bool Publish(Bitmap bmp)
    {
        if (_view == null) return false;

        Bitmap? scaled = null;
        Bitmap source = bmp;
        if (bmp.Width > MaxW || bmp.Height > MaxH)
        {
            double k = Math.Min((double)MaxW / bmp.Width, (double)MaxH / bmp.Height);
            int nw = Math.Max(2, (int)(bmp.Width * k));
            int nh = Math.Max(2, (int)(bmp.Height * k));
            scaled = new Bitmap(nw, nh, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(scaled))
            {
                g.DrawImage(bmp, 0, 0, nw, nh);
            }
            source = scaled;
        }

        try
        {
            int w = source.Width;
            int h = source.Height;
            BitmapData data = source.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                lock (_lock)
                {
                    int cur = Volatile.Read(ref *(int*)(_view + OffActive)) & 1;
                    int idx = 1 - cur;
                    byte* dst = _view + HeaderBytes + idx * BufBytes;
                    byte* src = (byte*)data.Scan0;
                    int stride = data.Stride;
                    long rowBytes = (long)w * 4;

                    for (int y = 0; y < h; y++)
                    {
                        byte* srow = stride >= 0 ? src + (long)y * stride : src + (long)(h - 1 - y) * (-stride);
                        byte* drow = dst + (long)(h - 1 - y) * rowBytes;
                        Buffer.MemoryCopy(srow, drow, rowBytes, rowBytes);
                    }

                    *(int*)(_view + (idx == 0 ? OffWidth0 : OffWidth1)) = w;
                    *(int*)(_view + (idx == 0 ? OffHeight0 : OffHeight1)) = h;
                    Thread.MemoryBarrier();
                    Interlocked.Exchange(ref *(int*)(_view + OffActive), idx);
                    Interlocked.Increment(ref *(int*)(_view + OffCounter));
                    *(long*)(_view + OffTick) = Environment.TickCount64;
                }
            }
            finally
            {
                source.UnlockBits(data);
            }
            return true;
        }
        finally
        {
            scaled?.Dispose();
        }
    }

    /// <summary>Marca la señal como inactiva para que la cámara virtual muestre el cartel de "sin señal".</summary>
    public void MarkOffline()
    {
        if (_view == null) return;
        *(long*)(_view + OffTick) = 0;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_view != null)
            {
                MarkOffline();
                UnmapViewOfFile((IntPtr)_view);
                _view = null;
            }
            if (_hMap != IntPtr.Zero)
            {
                CloseHandle(_hMap);
                _hMap = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)] public bool bInheritHandle;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileMappingW(IntPtr hFile, ref SECURITY_ATTRIBUTES lpAttributes, uint flProtect,
        uint dwMaximumSizeHigh, uint dwMaximumSizeLow, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh,
        uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InitializeSecurityDescriptor(IntPtr pSecurityDescriptor, uint dwRevision);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSecurityDescriptorDacl(IntPtr pSecurityDescriptor, [MarshalAs(UnmanagedType.Bool)] bool bDaclPresent,
        IntPtr pDacl, [MarshalAs(UnmanagedType.Bool)] bool bDaclDefaulted);
}
