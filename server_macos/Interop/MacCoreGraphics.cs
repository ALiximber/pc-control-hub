using System.Runtime.InteropServices;

namespace MacControlServer.Interop;

internal static class MacCoreGraphics
{
    public const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    public const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    public const string ImageIOLib = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    public const string AppServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    public const string LibObjC = "/usr/lib/libobjc.A.dylib";

    public const uint kCFStringEncodingUTF8 = 0x08000100;
    public const int kCFNumberFloat64Type = 13;

    // CGEventTapLocation
    public const uint kCGHIDEventTap = 0;

    // CGEventType
    public const uint kCGEventNull = 0;
    public const uint kCGEventLeftMouseDown = 1;
    public const uint kCGEventLeftMouseUp = 2;
    public const uint kCGEventRightMouseDown = 3;
    public const uint kCGEventRightMouseUp = 4;
    public const uint kCGEventMouseMoved = 5;
    public const uint kCGEventLeftMouseDragged = 6;
    public const uint kCGEventRightMouseDragged = 7;
    public const uint kCGEventOtherMouseDown = 25;
    public const uint kCGEventOtherMouseUp = 26;
    public const uint kCGEventOtherMouseDragged = 27;

    // CGMouseButton
    public const uint kCGMouseButtonLeft = 0;
    public const uint kCGMouseButtonRight = 1;
    public const uint kCGMouseButtonCenter = 2;

    // CGEventField
    public const uint kCGMouseEventClickState = 1;

    // CGScrollEventUnit
    public const uint kCGScrollEventUnitPixel = 0;
    public const uint kCGScrollEventUnitLine = 1;

    // CGEventFlags
    public const ulong kCGEventFlagMaskShift = 0x00020000UL;
    public const ulong kCGEventFlagMaskControl = 0x00040000UL;
    public const ulong kCGEventFlagMaskAlternate = 0x00080000UL;
    public const ulong kCGEventFlagMaskCommand = 0x00100000UL;

    // CGBitmapInfo: kCGImageAlphaNoneSkipFirst (5) | kCGBitmapByteOrder32Host (2 << 12)
    public const uint kCGBitmapRgb32Host = 5u | (2u << 12);
    public const int kCGInterpolationMedium = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct CGPoint
    {
        public double X;
        public double Y;

        public CGPoint(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CGSize
    {
        public double Width;
        public double Height;

        public CGSize(double width, double height)
        {
            Width = width;
            Height = height;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CGRect
    {
        public CGPoint Origin;
        public CGSize Size;

        public CGRect(double x, double y, double width, double height)
        {
            Origin = new CGPoint(x, y);
            Size = new CGSize(width, height);
        }
    }

    // --- CoreFoundation ---
    [DllImport(CoreFoundationLib)]
    public static extern void CFRelease(IntPtr cf);

    [DllImport(CoreFoundationLib)]
    public static extern IntPtr CFStringCreateWithCString(IntPtr alloc, string cStr, uint encoding);

    [DllImport(CoreFoundationLib)]
    public static extern IntPtr CFDataCreateMutable(IntPtr allocator, nint capacity);

    [DllImport(CoreFoundationLib)]
    public static extern nint CFDataGetLength(IntPtr theData);

    [DllImport(CoreFoundationLib)]
    public static extern IntPtr CFDataGetBytePtr(IntPtr theData);

    [DllImport(CoreFoundationLib)]
    public static extern IntPtr CFNumberCreate(IntPtr allocator, int theType, ref double valuePtr);

    [DllImport(CoreFoundationLib)]
    public static extern IntPtr CFDictionaryCreate(
        IntPtr allocator,
        IntPtr[] keys,
        IntPtr[] values,
        nint numValues,
        IntPtr keyCallBacks,
        IntPtr valueCallBacks);

    // --- ApplicationServices (Accessibility Trust) ---
    [DllImport(AppServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool AXIsProcessTrusted();

    [DllImport(AppServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool AXIsProcessTrustedWithOptions(IntPtr options);

    // --- CoreGraphics Displays & Capture ---
    [DllImport(CoreGraphicsLib)]
    public static extern int CGGetActiveDisplayList(uint maxDisplays, [Out] uint[] activeDisplays, out uint displayCount);

    [DllImport(CoreGraphicsLib)]
    public static extern uint CGMainDisplayID();

    [DllImport(CoreGraphicsLib)]
    public static extern CGRect CGDisplayBounds(uint display);

    [DllImport(CoreGraphicsLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool CGDisplayIsMain(uint display);

    [DllImport(CoreGraphicsLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool CGPreflightScreenCaptureAccess();

    [DllImport(CoreGraphicsLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool CGRequestScreenCaptureAccess();

    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGDisplayCreateImage(uint displayId);

    [DllImport(CoreGraphicsLib)]
    public static extern nuint CGImageGetWidth(IntPtr image);

    [DllImport(CoreGraphicsLib)]
    public static extern nuint CGImageGetHeight(IntPtr image);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGImageRelease(IntPtr image);

    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGColorSpaceCreateDeviceRGB();

    [DllImport(CoreGraphicsLib)]
    public static extern void CGColorSpaceRelease(IntPtr cs);

    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGBitmapContextCreate(
        IntPtr data,
        nuint width,
        nuint height,
        nuint bitsPerComponent,
        nuint bytesPerRow,
        IntPtr space,
        uint bitmapInfo);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextSetInterpolationQuality(IntPtr c, int quality);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextDrawImage(IntPtr c, CGRect rect, IntPtr image);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextSetRGBFillColor(IntPtr c, double red, double green, double blue, double alpha);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextSetRGBStrokeColor(IntPtr c, double red, double green, double blue, double alpha);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextSetLineWidth(IntPtr c, double width);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextFillEllipseInRect(IntPtr c, CGRect rect);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextStrokeEllipseInRect(IntPtr c, CGRect rect);

    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGBitmapContextCreateImage(IntPtr context);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGContextRelease(IntPtr c);

    // --- CoreGraphics Input Events ---
    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGEventCreate(IntPtr source);

    [DllImport(CoreGraphicsLib)]
    public static extern CGPoint CGEventGetLocation(IntPtr ev);

    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGEventCreateMouseEvent(
        IntPtr source,
        uint mouseType,
        CGPoint mouseCursorPosition,
        uint mouseButton);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGEventSetIntegerValueField(IntPtr ev, uint field, long value);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGEventSetFlags(IntPtr ev, ulong flags);

    // Non-variadic ABI-safe function for both Apple Silicon (arm64) and Intel (x64)
    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGEventCreateScrollWheelEvent2(
        IntPtr source,
        uint units,
        uint wheelCount,
        int wheel1,
        int wheel2,
        int wheel3);

    [DllImport(CoreGraphicsLib)]
    public static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort virtualKey, [MarshalAs(UnmanagedType.I1)] bool keyDown);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGEventKeyboardSetUnicodeString(IntPtr ev, nuint stringLength, ushort[] unicodeString);

    [DllImport(CoreGraphicsLib)]
    public static extern void CGEventPost(uint tap, IntPtr ev);

    // --- ImageIO (Hardware JPEG Encoding) ---
    [DllImport(ImageIOLib)]
    public static extern IntPtr CGImageDestinationCreateWithData(IntPtr data, IntPtr type, nint count, IntPtr options);

    [DllImport(ImageIOLib)]
    public static extern void CGImageDestinationAddImage(IntPtr idst, IntPtr image, IntPtr properties);

    [DllImport(ImageIOLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool CGImageDestinationFinalize(IntPtr idst);

    // --- Objective-C Runtime (for NSEvent Media Keys) ---
    [DllImport(LibObjC)]
    public static extern IntPtr objc_getClass(string name);

    [DllImport(LibObjC)]
    public static extern IntPtr sel_registerName(string name);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    public static extern IntPtr objc_msgSend_OtherEvent(
        IntPtr receiver,
        IntPtr selector,
        nuint eventType,
        CGPoint location,
        nuint modifierFlags,
        double timestamp,
        nint windowNumber,
        IntPtr context,
        short subtype,
        nint data1,
        nint data2);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    public static extern IntPtr objc_msgSend_NoArgs(IntPtr receiver, IntPtr selector);

    public static IntPtr GetExportedSymbolValue(string libraryPath, string symbolName)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return IntPtr.Zero;
        }

        if (NativeLibrary.TryLoad(libraryPath, out IntPtr libHandle) &&
            NativeLibrary.TryGetExport(libHandle, symbolName, out IntPtr symbolAddr))
        {
            return Marshal.ReadIntPtr(symbolAddr);
        }

        return IntPtr.Zero;
    }

    public static IntPtr GetExportedSymbolAddress(string libraryPath, string symbolName)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return IntPtr.Zero;
        }

        if (NativeLibrary.TryLoad(libraryPath, out IntPtr libHandle) &&
            NativeLibrary.TryGetExport(libHandle, symbolName, out IntPtr symbolAddr))
        {
            return symbolAddr;
        }

        return IntPtr.Zero;
    }
}
