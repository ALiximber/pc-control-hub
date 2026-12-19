using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using MacControlServer.Interop;
using MacControlServer.Models;
using static MacControlServer.Interop.MacCoreGraphics;

namespace MacControlServer.Services;

public sealed class MacScreenStreamService
{
    public IReadOnlyList<MonitorInfoDto> GetMonitors()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return [];
        }

        uint[] displays = MacInputService.GetActiveDisplays();
        var list = new List<MonitorInfoDto>(displays.Length);

        for (int i = 0; i < displays.Length; i++)
        {
            uint id = displays[i];
            CGRect bounds = CGDisplayBounds(id);
            bool isMain = CGDisplayIsMain(id);
            string label = isMain
                ? $"Pantalla Mac {i + 1} (Principal)"
                : $"Pantalla Mac {i + 1}";

            list.Add(new MonitorInfoDto
            {
                Index = i,
                Name = label,
                Width = Math.Max(1, (int)Math.Round(bounds.Size.Width)),
                Height = Math.Max(1, (int)Math.Round(bounds.Size.Height)),
                IsPrimary = isMain
            });
        }

        return list;
    }

    public static void EnsureScreenCapturePermissionPrompted()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        try
        {
            if (!CGPreflightScreenCaptureAccess())
            {
                _ = CGRequestScreenCaptureAccess();
            }
        }
        catch
        {
            // Older macOS fallback
        }
    }

    public async Task StreamScreenAsync(
        WebSocket socket,
        int monitorIndex,
        int fps,
        int quality,
        int maxWidth,
        CancellationToken appStoppingToken)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        EnsureScreenCapturePermissionPrompted();

        int clampedFps = Math.Clamp(fps, 1, 30);
        int clampedQuality = Math.Clamp(quality, 20, 90);
        int clampedMaxWidth = Math.Clamp(maxWidth, 480, 2560);
        double targetFrameMs = 1000.0 / clampedFps;
        double qualityNormalized = clampedQuality / 100.0;

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(appStoppingToken);
        CancellationToken ct = sessionCts.Token;

        Task closeListenerTask = ListenForClientCloseAsync(socket, sessionCts);

        IntPtr colorSpace = CGColorSpaceCreateDeviceRGB();
        IntPtr jpegUti = CFStringCreateWithCString(IntPtr.Zero, "public.jpeg", kCFStringEncodingUTF8);
        IntPtr qualityDict = CreateJpegQualityDictionary(qualityNormalized);

        var frameWatch = new Stopwatch();

        try
        {
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                frameWatch.Restart();

                uint[] displays = MacInputService.GetActiveDisplays();
                if (displays.Length == 0)
                {
                    await Task.Delay(250, ct);
                    continue;
                }

                int safeIdx = monitorIndex >= 0 && monitorIndex < displays.Length ? monitorIndex : 0;
                uint targetDisplay = displays[safeIdx];
                CGRect logicalBounds = CGDisplayBounds(targetDisplay);

                byte[]? jpegBytes = CaptureAndEncodeJpeg(
                    targetDisplay,
                    logicalBounds,
                    clampedMaxWidth,
                    colorSpace,
                    jpegUti,
                    qualityDict);

                if (jpegBytes is null || jpegBytes.Length == 0)
                {
                    await Task.Delay(250, ct);
                    continue;
                }

                if (socket.State != WebSocketState.Open || ct.IsCancellationRequested)
                {
                    break;
                }

                await socket.SendAsync(
                    new ArraySegment<byte>(jpegBytes),
                    WebSocketMessageType.Binary,
                    endOfMessage: true,
                    ct);

                double elapsedMs = frameWatch.Elapsed.TotalMilliseconds;
                int remainingDelayMs = (int)Math.Floor(targetFrameMs - elapsedMs);
                if (remainingDelayMs > 1)
                {
                    await Task.Delay(remainingDelayMs, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stream closed cleanly
        }
        catch (WebSocketException)
        {
            // Client disconnected
        }
        finally
        {
            sessionCts.Cancel();

            if (qualityDict != IntPtr.Zero) CFRelease(qualityDict);
            if (jpegUti != IntPtr.Zero) CFRelease(jpegUti);
            if (colorSpace != IntPtr.Zero) CGColorSpaceRelease(colorSpace);

            try
            {
                await closeListenerTask;
            }
            catch
            {
                // Ignore
            }

            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Stream ended", CancellationToken.None);
                }
                catch
                {
                    // Already closed
                }
            }
        }
    }

    private static unsafe byte[]? CaptureAndEncodeJpeg(
        uint displayId,
        CGRect logicalBounds,
        int maxWidth,
        IntPtr colorSpace,
        IntPtr jpegUti,
        IntPtr qualityDict)
    {
        IntPtr rawImage = CGDisplayCreateImage(displayId);
        if (rawImage == IntPtr.Zero)
        {
            return null;
        }

        IntPtr context = IntPtr.Zero;
        IntPtr scaledImage = IntPtr.Zero;
        IntPtr mutableData = IntPtr.Zero;
        IntPtr destination = IntPtr.Zero;

        try
        {
            int srcW = (int)CGImageGetWidth(rawImage);
            int srcH = (int)CGImageGetHeight(rawImage);
            if (srcW <= 0 || srcH <= 0)
            {
                return null;
            }

            int outW = Math.Min(srcW, maxWidth);
            int outH = Math.Max(1, (int)Math.Round((double)srcH * outW / srcW));

            context = CGBitmapContextCreate(
                IntPtr.Zero,
                (nuint)outW,
                (nuint)outH,
                8,
                (nuint)(outW * 4),
                colorSpace,
                kCGBitmapRgb32Host);

            if (context == IntPtr.Zero)
            {
                return null;
            }

            CGContextSetInterpolationQuality(context, kCGInterpolationMedium);
            CGContextDrawImage(context, new CGRect(0, 0, outW, outH), rawImage);

            // Overlay crisp cursor indicator at live Quartz cursor position (Quartz context origin is bottom-left)
            if (logicalBounds.Size.Width > 0 && logicalBounds.Size.Height > 0)
            {
                CGPoint cursor = MacInputService.GetCurrentCursorPosition();
                double normX = (cursor.X - logicalBounds.Origin.X) / logicalBounds.Size.Width;
                double normY = (cursor.Y - logicalBounds.Origin.Y) / logicalBounds.Size.Height;

                if (normX is >= 0.0 and <= 1.0 && normY is >= 0.0 and <= 1.0)
                {
                    double cx = normX * outW;
                    double cy = (1.0 - normY) * outH;
                    const double r = 6.0;

                    CGContextSetRGBFillColor(context, 1.0, 1.0, 1.0, 0.92);
                    CGContextFillEllipseInRect(context, new CGRect(cx - r, cy - r, r * 2, r * 2));

                    CGContextSetRGBStrokeColor(context, 0.0, 0.12, 0.18, 0.95);
                    CGContextSetLineWidth(context, 2.0);
                    CGContextStrokeEllipseInRect(context, new CGRect(cx - r, cy - r, r * 2, r * 2));
                }
            }

            scaledImage = CGBitmapContextCreateImage(context);
            if (scaledImage == IntPtr.Zero)
            {
                return null;
            }

            mutableData = CFDataCreateMutable(IntPtr.Zero, 0);
            if (mutableData == IntPtr.Zero)
            {
                return null;
            }

            destination = CGImageDestinationCreateWithData(mutableData, jpegUti, 1, IntPtr.Zero);
            if (destination == IntPtr.Zero)
            {
                return null;
            }

            CGImageDestinationAddImage(destination, scaledImage, qualityDict);
            if (!CGImageDestinationFinalize(destination))
            {
                return null;
            }

            nint byteLen = CFDataGetLength(mutableData);
            IntPtr bytePtr = CFDataGetBytePtr(mutableData);
            if (byteLen <= 0 || bytePtr == IntPtr.Zero)
            {
                return null;
            }

            byte[] result = new byte[(int)byteLen];
            Marshal.Copy(bytePtr, result, 0, (int)byteLen);
            return result;
        }
        finally
        {
            if (destination != IntPtr.Zero) CFRelease(destination);
            if (mutableData != IntPtr.Zero) CFRelease(mutableData);
            if (scaledImage != IntPtr.Zero) CGImageRelease(scaledImage);
            if (context != IntPtr.Zero) CGContextRelease(context);
            CGImageRelease(rawImage);
        }
    }

    private static IntPtr CreateJpegQualityDictionary(double quality)
    {
        IntPtr qualityKey = GetExportedSymbolValue(ImageIOLib, "kCGImageDestinationLossyCompressionQuality");
        IntPtr keyCb = GetExportedSymbolAddress(CoreFoundationLib, "kCFTypeDictionaryKeyCallBacks");
        IntPtr valCb = GetExportedSymbolAddress(CoreFoundationLib, "kCFTypeDictionaryValueCallBacks");

        if (qualityKey == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        double q = Math.Clamp(quality, 0.1, 1.0);
        IntPtr cfNum = CFNumberCreate(IntPtr.Zero, kCFNumberFloat64Type, ref q);
        if (cfNum == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            return CFDictionaryCreate(IntPtr.Zero, [qualityKey], [cfNum], 1, keyCb, valCb);
        }
        finally
        {
            CFRelease(cfNum);
        }
    }

    private static async Task ListenForClientCloseAsync(WebSocket socket, CancellationTokenSource sessionCts)
    {
        byte[] buffer = new byte[256];
        try
        {
            while (socket.State == WebSocketState.Open && !sessionCts.IsCancellationRequested)
            {
                WebSocketReceiveResult res = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), sessionCts.Token);
                if (res.MessageType == WebSocketMessageType.Close)
                {
                    sessionCts.Cancel();
                    break;
                }
            }
        }
        catch
        {
            sessionCts.Cancel();
        }
    }
}
