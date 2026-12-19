using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;

namespace PcControlServer.Services;

public sealed class MfH264Encoder : IDisposable
{
    private const int MF_EVENT_FLAG_NO_WAIT = 1;
    private const uint METransformNeedInput = 601;
    private const uint METransformHaveOutput = 602;
    private const int MF_E_TRANSFORM_NEED_MORE_INPUT = unchecked((int)0xC00D6D72);
    private const int MF_E_NO_EVENTS_AVAILABLE = unchecked((int)0xC00D3E80);

    private static readonly Guid FormatH264 = VideoFormatGuids.FromFourCC(new FourCC("H264"));
    private static readonly Guid FormatNv12 = VideoFormatGuids.FromFourCC(new FourCC("NV12"));

    // Standard Windows CodecAPI property keys (codecapi.h)
    private static readonly Guid CodecApiLowLatencyMode = new(0x9c27891a, 0xed7a, 0x40e1, 0x88, 0xe8, 0xb2, 0x27, 0x27, 0xa0, 0x24, 0xee);
    private static readonly Guid CodecApiGopSize = new(0x95f31b26, 0x95a4, 0x41aa, 0x93, 0x03, 0x24, 0x6a, 0x7f, 0xc6, 0xee, 0xf1);
    private static readonly Guid CodecApiBPictureCount = new(0x8d390aac, 0xdc5c, 0x4200, 0xb5, 0x7f, 0x81, 0x4d, 0x04, 0xba, 0xba, 0xb2);
    private static readonly Guid CodecApiForceKeyFrame = new(0x398c1b98, 0x8353, 0x475a, 0x9e, 0xf2, 0x8f, 0x26, 0x5d, 0x26, 0x3e, 0xe4);

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct PropVariantValue
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public short boolVal;
        [FieldOffset(8)] public uint uintVal;
    }

    [ComImport]
    [Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICodecApiNative
    {
        [PreserveSig] int IsSupported([In] ref Guid api);
        [PreserveSig] int IsModifiable([In] ref Guid api);
        [PreserveSig] int GetParameterRange([In] ref Guid api, IntPtr min, IntPtr max, IntPtr step);
        [PreserveSig] int GetParameterValues([In] ref Guid api, IntPtr values, IntPtr count);
        [PreserveSig] int GetDefaultValue([In] ref Guid api, IntPtr val);
        [PreserveSig] int GetValue([In] ref Guid api, out PropVariantValue val);
        [PreserveSig] int SetValue([In] ref Guid api, [In] ref PropVariantValue val);
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateDXGIDeviceManager(out uint resetToken, out IntPtr ppDeviceManager);

    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly long _frameDurationHns;

    private IMFDXGIDeviceManager? _dxgiManager;
    private IMFTransform? _transform;
    private IMFMediaEventGenerator? _eventGen;
    private ICodecApiNative? _codecApi;

    private bool _isAsyncMft;
    private bool _useDxgiSurfaceInput;
    private bool _mftProvidesOutputSamples;
    private int _outputBufferSize;
    private int _inputStreamId;
    private int _outputStreamId;
    private int _pendingNeedInputCount;
    private long _sampleTimestampHns;
    private byte[]? _cpuNv12Scratch;
    private volatile bool _keyframeRequested = true;

    public string EncoderName { get; private set; } = "H.264 MFT";
    public bool IsHardwareAccelerated => _useDxgiSurfaceInput;

    static MfH264Encoder()
    {
        MediaFactory.MFStartup();
    }

    public MfH264Encoder(ID3D11Device d3dDevice, int width, int height, int fps, int bitrateKbps)
    {
        _width = width;
        _height = height;
        _fps = Math.Clamp(fps, 1, 60);
        _frameDurationHns = 10_000_000L / _fps;
        uint bitrateBps = (uint)Math.Clamp(bitrateKbps, 800, 25_000) * 1000u;

        // 1. Try GPU Hardware H.264 MFT first (Intel QuickSync / NVIDIA NVENC / AMD AMF)
        if (!TryInitializeEncoder(d3dDevice, bitrateBps, preferHardware: true))
        {
            DisposeInternal();
            // 2. Fallback to built-in Low-Latency Synchronous H.264 MFT
            if (!TryInitializeEncoder(null, bitrateBps, preferHardware: false))
            {
                DisposeInternal();
                throw new InvalidOperationException("No fue posible inicializar ningún codificador H.264 de Media Foundation.");
            }
        }
    }

    public void RequestKeyFrame()
    {
        _keyframeRequested = true;
    }

    public List<byte[]> EncodeFrame(DxgiDesktopCapturer capturer)
    {
        var packets = new List<byte[]>(2);
        if (_transform is null)
        {
            return packets;
        }

        if (_keyframeRequested)
        {
            _keyframeRequested = false;
            TrySetCodecUInt(CodecApiForceKeyFrame, 1u);
        }

        if (_isAsyncMft && _eventGen is not null)
        {
            DrainAsyncEvents(packets);

            if (_pendingNeedInputCount <= 0)
            {
                WaitForAsyncInputOrOutput(packets, maxWaitMs: 12);
            }

            if (_pendingNeedInputCount > 0)
            {
                using IMFSample sample = CreateInputSample(capturer);
                try
                {
                    _transform.ProcessInput(_inputStreamId, sample, 0);
                    _pendingNeedInputCount--;
                    _sampleTimestampHns += _frameDurationHns;
                }
                catch
                {
                    // Ignore transient busy state
                }
            }

            WaitForAsyncOutput(packets, maxWaitMs: 14);
        }
        else
        {
            using IMFSample sample = CreateInputSample(capturer);
            try
            {
                _transform.ProcessInput(_inputStreamId, sample, 0);
                _sampleTimestampHns += _frameDurationHns;
            }
            catch
            {
                // Drain output below if buffer was full
            }
            DrainSyncOutputs(packets);
        }

        return packets;
    }

    private IMFSample CreateInputSample(DxgiDesktopCapturer capturer)
    {
        IMFSample sample = MediaFactory.MFCreateSample();
        sample.SampleTime = _sampleTimestampHns;
        sample.SampleDuration = _frameDurationHns;

        if (_useDxgiSurfaceInput && capturer.Nv12GpuTexture is not null)
        {
            using IMFMediaBuffer dxgiBuffer = MediaFactory.MFCreateDXGISurfaceBuffer(
                typeof(ID3D11Texture2D).GUID,
                capturer.Nv12GpuTexture,
                0,
                false);
            dxgiBuffer.CurrentLength = _width * _height * 3 / 2;
            sample.AddBuffer(dxgiBuffer);
        }
        else
        {
            int nv12Size = _width * _height * 3 / 2;
            _cpuNv12Scratch ??= new byte[nv12Size];
            capturer.CopyNv12ToBuffer(_cpuNv12Scratch);

            using IMFMediaBuffer memBuffer = MediaFactory.MFCreateMemoryBuffer(nv12Size);
            memBuffer.Lock(out IntPtr ptr, out _, out _);
            try
            {
                Marshal.Copy(_cpuNv12Scratch, 0, ptr, nv12Size);
            }
            finally
            {
                memBuffer.Unlock();
            }
            memBuffer.CurrentLength = nv12Size;
            sample.AddBuffer(memBuffer);
        }

        return sample;
    }

    private void DrainAsyncEvents(List<byte[]> packets)
    {
        if (_eventGen is null) return;

        while (true)
        {
            IMFMediaEvent? ev = null;
            try
            {
                ev = _eventGen.GetEvent(MF_EVENT_FLAG_NO_WAIT);
            }
            catch (SharpGenException ex) when (ex.ResultCode.Code == MF_E_NO_EVENTS_AVAILABLE)
            {
                break;
            }
            catch
            {
                break;
            }

            if (ev is null) break;

            using (ev)
            {
                uint type = (uint)ev.EventType;
                if (type == METransformNeedInput)
                {
                    _pendingNeedInputCount++;
                }
                else if (type == METransformHaveOutput)
                {
                    if (TryPullSingleOutput(out byte[]? nal) && nal is { Length: > 0 })
                    {
                        packets.Add(nal);
                    }
                }
            }
        }
    }

    private void WaitForAsyncInputOrOutput(List<byte[]> packets, int maxWaitMs)
    {
        long start = Environment.TickCount64;
        while (_pendingNeedInputCount <= 0 && (Environment.TickCount64 - start) < maxWaitMs)
        {
            DrainAsyncEvents(packets);
            if (_pendingNeedInputCount > 0) break;
            Thread.Sleep(1);
        }
    }

    private void WaitForAsyncOutput(List<byte[]> packets, int maxWaitMs)
    {
        long start = Environment.TickCount64;
        int initialCount = packets.Count;
        while ((Environment.TickCount64 - start) < maxWaitMs)
        {
            DrainAsyncEvents(packets);
            if (packets.Count > initialCount)
            {
                break;
            }
            Thread.Sleep(1);
        }
    }

    private void DrainSyncOutputs(List<byte[]> packets)
    {
        while (TryPullSingleOutput(out byte[]? nal))
        {
            if (nal is { Length: > 0 })
            {
                packets.Add(nal);
            }
        }
    }

    private bool TryPullSingleOutput(out byte[]? nalBytes)
    {
        nalBytes = null;
        if (_transform is null) return false;

        IMFSample? preAllocatedSample = null;
        IMFMediaBuffer? preAllocatedBuffer = null;

        try
        {
            if (!_mftProvidesOutputSamples)
            {
                preAllocatedSample = MediaFactory.MFCreateSample();
                preAllocatedBuffer = MediaFactory.MFCreateMemoryBuffer(Math.Max(65536, _outputBufferSize));
                preAllocatedSample.AddBuffer(preAllocatedBuffer);
            }

            var outputData = new OutputDataBuffer
            {
                StreamID = _outputStreamId,
                Sample = preAllocatedSample,
                Status = 0,
                Events = null
            };

            Result hr = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref outputData, out _);
            outputData.Events?.Dispose();

            if (hr.Code == MF_E_TRANSFORM_NEED_MORE_INPUT || hr.Failure)
            {
                return false;
            }

            IMFSample? producedSample = outputData.Sample ?? preAllocatedSample;
            if (producedSample is null)
            {
                return false;
            }

            try
            {
                using IMFMediaBuffer contiguous = producedSample.ConvertToContiguousBuffer();
                contiguous.Lock(out IntPtr dataPtr, out _, out int currentLen);
                try
                {
                    if (currentLen > 0 && dataPtr != IntPtr.Zero)
                    {
                        nalBytes = new byte[currentLen];
                        Marshal.Copy(dataPtr, nalBytes, 0, currentLen);
                    }
                }
                finally
                {
                    contiguous.Unlock();
                }
            }
            finally
            {
                if (!ReferenceEquals(producedSample, preAllocatedSample))
                {
                    producedSample.Dispose();
                }
            }

            return nalBytes is { Length: > 0 };
        }
        catch
        {
            return false;
        }
        finally
        {
            preAllocatedBuffer?.Dispose();
            preAllocatedSample?.Dispose();
        }
    }

    private bool TryInitializeEncoder(ID3D11Device? d3dDevice, uint bitrateBps, bool preferHardware)
    {
        var inReg = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = FormatNv12 };
        var outReg = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = FormatH264 };

        uint flags = preferHardware
            ? (uint)(EnumFlag.EnumFlagHardware | EnumFlag.EnumFlagAsyncmft | EnumFlag.EnumFlagSyncmft | EnumFlag.EnumFlagSortandfilter)
            : (uint)(EnumFlag.EnumFlagSyncmft | EnumFlag.EnumFlagLocalmft | EnumFlag.EnumFlagSortandfilter);

        IntPtr ppActivate;
        uint count;
        try
        {
            MediaFactory.MFTEnumEx(
                TransformCategoryGuids.VideoEncoder,
                flags,
                inReg,
                outReg,
                out ppActivate,
                out count);
        }
        catch
        {
            return false;
        }

        if (count == 0 || ppActivate == IntPtr.Zero)
        {
            return false;
        }

        var activates = new IMFActivate[count];
        for (int i = 0; i < count; i++)
        {
            IntPtr ptr = Marshal.ReadIntPtr(ppActivate, i * IntPtr.Size);
            activates[i] = new IMFActivate(ptr);
        }
        Marshal.FreeCoTaskMem(ppActivate);

        try
        {
            for (int i = 0; i < activates.Length; i++)
            {
                if (TryActivateSingleMft(activates[i], d3dDevice, bitrateBps, preferHardware))
                {
                    return true;
                }
                DisposeInternal();
            }
            return false;
        }
        finally
        {
            foreach (var act in activates)
            {
                act.Dispose();
            }
        }
    }

    private bool TryActivateSingleMft(IMFActivate activate, ID3D11Device? d3dDevice, uint bitrateBps, bool useHardware)
    {
        try
        {
            _transform = activate.ActivateObject<IMFTransform>();
            EncoderName = useHardware ? "Hardware H.264 (DXGI GPU)" : "Low-Latency H.264 (DXGI)";

            _isAsyncMft = false;
            IMFAttributes? attrs = null;
            try
            {
                attrs = _transform.Attributes;
            }
            catch
            {
                attrs = null;
            }

            if (attrs is not null)
            {
                using (attrs)
                {
                    if (attrs.GetUInt32(TransformAttributeKeys.TransformAsync, out uint isAsyncVal).Success && isAsyncVal != 0)
                    {
                        attrs.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
                        _isAsyncMft = true;
                    }
                    try
                    {
                        attrs.Set(CodecApiLowLatencyMode, 1u);
                    }
                    catch
                    {
                        // Optional attribute
                    }
                }
            }

            try
            {
                int[] inIds = new int[1];
                int[] outIds = new int[1];
                _transform.GetStreamIDs(1, inIds, 1, outIds);
                _inputStreamId = inIds[0];
                _outputStreamId = outIds[0];
            }
            catch
            {
                _inputStreamId = 0;
                _outputStreamId = 0;
            }

            if (useHardware && d3dDevice is not null)
            {
                try
                {
                    _dxgiManager = MediaFactory.MFCreateDXGIDeviceManager();
                    _dxgiManager.ResetDevice(d3dDevice);
                    _transform.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)(nint)_dxgiManager.NativePointer);
                    _useDxgiSurfaceInput = true;
                }
                catch
                {
                    _useDxgiSurfaceInput = false;
                }
            }

            Guid codecApiIid = typeof(ICodecApiNative).GUID;
            if (Marshal.QueryInterface(_transform.NativePointer, ref codecApiIid, out IntPtr codecApiPtr) == 0 &&
                codecApiPtr != IntPtr.Zero)
            {
                _codecApi = (ICodecApiNative)Marshal.GetObjectForIUnknown(codecApiPtr);
                Marshal.Release(codecApiPtr);

                TrySetCodecBool(CodecApiLowLatencyMode, true);
                TrySetCodecUInt(CodecApiBPictureCount, 0u);
                TrySetCodecUInt(CodecApiGopSize, (uint)(_fps * 2));
            }

            ulong packedSize = ((ulong)(uint)_width << 32) | (uint)_height;
            ulong packedRate = ((ulong)(uint)_fps << 32) | 1u;
            ulong packedPar = (1UL << 32) | 1u;

            // Output MediaType (H.264 Baseline Low-Latency) MUST be set first
            using (IMFMediaType outType = MediaFactory.MFCreateMediaType())
            {
                outType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                outType.Set(MediaTypeAttributeKeys.Subtype, FormatH264);
                outType.Set(MediaTypeAttributeKeys.AvgBitrate, bitrateBps);
                outType.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
                outType.Set(MediaTypeAttributeKeys.FrameSize, packedSize);
                outType.Set(MediaTypeAttributeKeys.FrameRate, packedRate);
                outType.Set(MediaTypeAttributeKeys.PixelAspectRatio, packedPar);
                outType.Set(MediaTypeAttributeKeys.Mpeg2Profile, 66u);

                _transform.SetOutputType(_outputStreamId, outType, 0);
            }

            // Input MediaType (NV12)
            using (IMFMediaType inType = MediaFactory.MFCreateMediaType())
            {
                inType.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                inType.Set(MediaTypeAttributeKeys.Subtype, FormatNv12);
                inType.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
                inType.Set(MediaTypeAttributeKeys.FrameSize, packedSize);
                inType.Set(MediaTypeAttributeKeys.FrameRate, packedRate);
                inType.Set(MediaTypeAttributeKeys.PixelAspectRatio, packedPar);

                _transform.SetInputType(_inputStreamId, inType, 0);
            }

            OutputStreamInfo outInfo = _transform.GetOutputStreamInfo(_outputStreamId);
            var outFlags = (OutputStreamInfoFlags)outInfo.Flags;
            _mftProvidesOutputSamples = (outFlags & (OutputStreamInfoFlags.OutputStreamProvidesSamples | OutputStreamInfoFlags.OutputStreamCanProvideSamples)) != 0;
            _outputBufferSize = Math.Max(65536, outInfo.Size);

            if (_isAsyncMft)
            {
                _eventGen = _transform.QueryInterfaceOrNull<IMFMediaEventGenerator>();
                if (_eventGen is null)
                {
                    return false;
                }
            }

            _transform.ProcessMessage(TMessageType.MessageCommandFlush, 0);
            _transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
            _transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void TrySetCodecBool(Guid key, bool value)
    {
        if (_codecApi is null) return;
        var pv = new PropVariantValue
        {
            vt = 11,
            boolVal = value ? (short)-1 : (short)0
        };
        _ = _codecApi.SetValue(ref key, ref pv);
    }

    private void TrySetCodecUInt(Guid key, uint value)
    {
        if (_codecApi is null) return;
        var pv = new PropVariantValue
        {
            vt = 19,
            uintVal = value
        };
        _ = _codecApi.SetValue(ref key, ref pv);
    }

    private void DisposeInternal()
    {
        if (_transform is not null)
        {
            try
            {
                _transform.ProcessMessage(TMessageType.MessageNotifyEndOfStream, 0);
                _transform.ProcessMessage(TMessageType.MessageNotifyEndStreaming, 0);
            }
            catch
            {
                // Ignore during teardown
            }
        }

        _eventGen?.Dispose();
        _eventGen = null;

        if (_codecApi is not null && Marshal.IsComObject(_codecApi))
        {
            Marshal.ReleaseComObject(_codecApi);
        }
        _codecApi = null;

        _transform?.Dispose();
        _transform = null;

        _dxgiManager?.Dispose();
        _dxgiManager = null;
    }

    public void Dispose()
    {
        DisposeInternal();
    }
}
