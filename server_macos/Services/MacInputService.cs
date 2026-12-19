using MacControlServer.Interop;
using MacControlServer.Models;
using static MacControlServer.Interop.MacCoreGraphics;

namespace MacControlServer.Services;

public sealed class MacInputService
{
    public const int NX_KEYTYPE_PLAY = 16;
    public const int NX_KEYTYPE_NEXT = 17;
    public const int NX_KEYTYPE_PREVIOUS = 18;

    private readonly ConfigProvider _configProvider;
    private readonly object _accumLock = new();
    private double _remMoveX;
    private double _remMoveY;
    private double _remScrollX;
    private double _remScrollY;
    private bool _isLeftDown;
    private bool _isRightDown;

    private readonly object _heldLock = new();
    private readonly HashSet<ushort> _heldKeyCodes = [];

    // macOS Virtual KeyCodes (Carbon Events.h / HIToolbox)
    private static readonly Dictionary<string, ushort> MacKeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = 0x00, ["S"] = 0x01, ["D"] = 0x02, ["F"] = 0x03, ["H"] = 0x04,
        ["G"] = 0x05, ["Z"] = 0x06, ["X"] = 0x07, ["C"] = 0x08, ["V"] = 0x09,
        ["B"] = 0x0B, ["Q"] = 0x0C, ["W"] = 0x0D, ["E"] = 0x0E, ["R"] = 0x0F,
        ["Y"] = 0x10, ["T"] = 0x11, ["1"] = 0x12, ["2"] = 0x13, ["3"] = 0x14,
        ["4"] = 0x15, ["6"] = 0x16, ["5"] = 0x17, ["9"] = 0x19, ["7"] = 0x1A,
        ["8"] = 0x1C, ["0"] = 0x1D, ["O"] = 0x1F, ["U"] = 0x20, ["I"] = 0x22,
        ["P"] = 0x23, ["L"] = 0x25, ["J"] = 0x26, ["K"] = 0x28, ["N"] = 0x2D,
        ["M"] = 0x2E,

        ["EQUALS"] = 0x18, ["="] = 0x18,
        ["MINUS"] = 0x1B, ["-"] = 0x1B,
        ["RBRACKET"] = 0x1E, ["]"] = 0x1E,
        ["LBRACKET"] = 0x21, ["["] = 0x21,
        ["QUOTE"] = 0x27, ["'"] = 0x27,
        ["SEMICOLON"] = 0x29, [";"] = 0x29,
        ["BACKSLASH"] = 0x2A, ["\\"] = 0x2A,
        ["COMMA"] = 0x2B, [","] = 0x2B,
        ["SLASH"] = 0x2C, ["/"] = 0x2C,
        ["PERIOD"] = 0x2F, ["."] = 0x2F,
        ["GRAVE"] = 0x32, ["`"] = 0x32,

        ["ENTER"] = 0x24,
        ["RETURN"] = 0x24,
        ["TAB"] = 0x30,
        ["SPACE"] = 0x31,
        ["BACKSPACE"] = 0x33,
        ["ESC"] = 0x35,
        ["ESCAPE"] = 0x35,
        ["CMD"] = 0x37,
        ["WIN"] = 0x37,
        ["LWIN"] = 0x37,
        ["RWIN"] = 0x36,
        ["SHIFT"] = 0x38,
        ["LSHIFT"] = 0x38,
        ["RSHIFT"] = 0x3C,
        ["CAPSLOCK"] = 0x39,
        ["ALT"] = 0x3A,
        ["OPTION"] = 0x3A,
        ["LALT"] = 0x3A,
        ["RALT"] = 0x3D,
        ["CTRL"] = 0x3B,
        ["LCTRL"] = 0x3B,
        ["RCTRL"] = 0x3E,

        ["F1"] = 0x7A, ["F2"] = 0x78, ["F3"] = 0x63, ["F4"] = 0x76,
        ["F5"] = 0x60, ["F6"] = 0x61, ["F7"] = 0x62, ["F8"] = 0x64,
        ["F9"] = 0x65, ["F10"] = 0x6D, ["F11"] = 0x67, ["F12"] = 0x6F,

        ["PRTSC"] = 0x69,
        ["INSERT"] = 0x72,
        ["INS"] = 0x72,
        ["HOME"] = 0x73,
        ["PGUP"] = 0x74,
        ["PAGEUP"] = 0x74,
        ["DELETE"] = 0x75,
        ["DEL"] = 0x75,
        ["END"] = 0x77,
        ["PGDN"] = 0x79,
        ["PAGEDOWN"] = 0x79,
        ["LEFT"] = 0x7B,
        ["RIGHT"] = 0x7C,
        ["DOWN"] = 0x7D,
        ["UP"] = 0x7E
    };

    public MacInputService(ConfigProvider configProvider)
    {
        _configProvider = configProvider;
    }

    public static bool PromptAccessibilityIfNeeded()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        try
        {
            if (AXIsProcessTrusted())
            {
                return true;
            }

            IntPtr promptKey = GetExportedSymbolValue(AppServicesLib, "kAXTrustedCheckOptionPrompt");
            IntPtr cfTrue = GetExportedSymbolValue(CoreFoundationLib, "kCFBooleanTrue");
            IntPtr keyCb = GetExportedSymbolAddress(CoreFoundationLib, "kCFTypeDictionaryKeyCallBacks");
            IntPtr valCb = GetExportedSymbolAddress(CoreFoundationLib, "kCFTypeDictionaryValueCallBacks");

            if (promptKey != IntPtr.Zero && cfTrue != IntPtr.Zero)
            {
                IntPtr dict = CFDictionaryCreate(IntPtr.Zero, [promptKey], [cfTrue], 1, keyCb, valCb);
                if (dict != IntPtr.Zero)
                {
                    try
                    {
                        return AXIsProcessTrustedWithOptions(dict);
                    }
                    finally
                    {
                        CFRelease(dict);
                    }
                }
            }

            return AXIsProcessTrusted();
        }
        catch
        {
            return false;
        }
    }

    internal static CGPoint GetCurrentCursorPosition()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return new CGPoint(0, 0);
        }

        IntPtr ev = CGEventCreate(IntPtr.Zero);
        if (ev == IntPtr.Zero)
        {
            return new CGPoint(0, 0);
        }

        try
        {
            return CGEventGetLocation(ev);
        }
        finally
        {
            CFRelease(ev);
        }
    }

    public void MoveMouseRelative(double dx, double dy)
    {
        if (!OperatingSystem.IsMacOS() || double.IsNaN(dx) || double.IsNaN(dy))
        {
            return;
        }

        double stepX;
        double stepY;
        lock (_accumLock)
        {
            _remMoveX += dx;
            _remMoveY += dy;
            stepX = Math.Truncate(_remMoveX);
            stepY = Math.Truncate(_remMoveY);
            _remMoveX -= stepX;
            _remMoveY -= stepY;
        }

        if (stepX == 0 && stepY == 0)
        {
            return;
        }

        CGPoint current = GetCurrentCursorPosition();
        CGPoint target = ClampPointToUnionBounds(new CGPoint(current.X + stepX, current.Y + stepY));

        uint moveEventType = _isLeftDown
            ? kCGEventLeftMouseDragged
            : (_isRightDown ? kCGEventRightMouseDragged : kCGEventMouseMoved);
        uint btn = _isRightDown ? kCGMouseButtonRight : kCGMouseButtonLeft;

        PostMouseEvent(moveEventType, target, btn, clickCount: 0);
    }

    public bool MouseClick(string button, string action)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        CGPoint pos = GetCurrentCursorPosition();
        return PostButtonActionAt(pos, button, action, doubleClick: false);
    }

    public void MouseScroll(double dx, double dy)
    {
        if (!OperatingSystem.IsMacOS() || double.IsNaN(dx) || double.IsNaN(dy))
        {
            return;
        }

        int wheelX;
        int wheelY;
        lock (_accumLock)
        {
            _remScrollX += dx * 0.35;
            _remScrollY += dy * 0.35;
            wheelX = (int)Math.Truncate(_remScrollX);
            wheelY = (int)Math.Truncate(_remScrollY);
            _remScrollX -= wheelX;
            _remScrollY -= wheelY;
        }

        if (wheelX == 0 && wheelY == 0)
        {
            return;
        }

        IntPtr scrollEv = CGEventCreateScrollWheelEvent2(
            IntPtr.Zero,
            kCGScrollEventUnitPixel,
            2,
            wheelY,
            wheelX,
            0);

        if (scrollEv != IntPtr.Zero)
        {
            try
            {
                CGEventPost(kCGHIDEventTap, scrollEv);
            }
            finally
            {
                CFRelease(scrollEv);
            }
        }
    }

    public void SendTextUnicode(string text)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrEmpty(text))
        {
            return;
        }

        const int chunkSize = 16;
        int index = 0;

        while (index < text.Length)
        {
            if (text[index] == '\r')
            {
                index++;
                continue;
            }

            if (text[index] == '\n')
            {
                PostVirtualKey(0x24, keyDown: true, flags: 0);
                PostVirtualKey(0x24, keyDown: false, flags: 0);
                index++;
                continue;
            }

            int len = 0;
            while (index + len < text.Length && len < chunkSize && text[index + len] != '\r' && text[index + len] != '\n')
            {
                len++;
            }

            if (len > 1 && char.IsHighSurrogate(text[index + len - 1]))
            {
                len--;
            }

            ushort[] utf16 = new ushort[len];
            for (int i = 0; i < len; i++)
            {
                utf16[i] = text[index + i];
            }

            IntPtr downEv = CGEventCreateKeyboardEvent(IntPtr.Zero, 0, keyDown: true);
            IntPtr upEv = CGEventCreateKeyboardEvent(IntPtr.Zero, 0, keyDown: false);
            try
            {
                if (downEv != IntPtr.Zero)
                {
                    CGEventKeyboardSetUnicodeString(downEv, (nuint)len, utf16);
                    CGEventPost(kCGHIDEventTap, downEv);
                }
                if (upEv != IntPtr.Zero)
                {
                    CGEventKeyboardSetUnicodeString(upEv, (nuint)len, utf16);
                    CGEventPost(kCGHIDEventTap, upEv);
                }
            }
            finally
            {
                if (downEv != IntPtr.Zero) CFRelease(downEv);
                if (upEv != IntPtr.Zero) CFRelease(upEv);
            }

            index += len;
        }
    }

    public bool SendKeyAction(string rawKey, string rawAction)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        string key = (rawKey ?? string.Empty).Trim();
        if (!MacKeyMap.TryGetValue(key, out ushort vk))
        {
            return false;
        }

        string action = (rawAction ?? "press").Trim().ToLowerInvariant();
        switch (action)
        {
            case "down":
                lock (_heldLock) { _heldKeyCodes.Add(vk); }
                PostVirtualKey(vk, keyDown: true, flags: 0);
                return true;
            case "up":
                lock (_heldLock) { _heldKeyCodes.Remove(vk); }
                PostVirtualKey(vk, keyDown: false, flags: 0);
                return true;
            case "press":
                PostVirtualKey(vk, keyDown: true, flags: 0);
                PostVirtualKey(vk, keyDown: false, flags: 0);
                return true;
            default:
                return false;
        }
    }

    public void ReleaseAllHeldKeys()
    {
        if (!OperatingSystem.IsMacOS()) return;
        List<ushort> codes;
        lock (_heldLock)
        {
            if (_heldKeyCodes.Count == 0) return;
            codes = _heldKeyCodes.ToList();
            _heldKeyCodes.Clear();
        }
        foreach (ushort vk in codes)
        {
            PostVirtualKey(vk, keyDown: false, flags: 0);
        }
    }

    public bool SendKeyCombo(IReadOnlyList<string> rawKeys)
    {
        if (!OperatingSystem.IsMacOS() || rawKeys.Count == 0)
        {
            return false;
        }

        List<string> keys = rawKeys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim().ToUpperInvariant())
            .ToList();

        if (keys.Count == 0)
        {
            return false;
        }

        if (_configProvider.Current.MapCtrlShortcutsToCommand)
        {
            if (keys.Count == 2 && keys[0] == "ALT" && keys[1] == "TAB")
            {
                keys[0] = "CMD";
            }
            else if (keys.Count == 2 && keys[0] == "WIN" && keys[1] == "D")
            {
                keys = ["F11"];
            }
            else if (keys.Count == 1 && keys[0] == "WIN")
            {
                keys = ["CMD", "SPACE"];
            }
            else if (keys.Count == 2 && keys[0] == "CTRL" && keys[1] is "C" or "V" or "X" or "Z" or "A" or "S" or "F" or "T" or "W")
            {
                keys[0] = "CMD";
            }
        }

        ulong modifierFlags = 0;
        List<ushort> resolvedKeyCodes = new(keys.Count);

        foreach (string k in keys)
        {
            if (!MacKeyMap.TryGetValue(k, out ushort vk))
            {
                return false;
            }

            switch (k)
            {
                case "CMD" or "WIN" or "LWIN" or "RWIN":
                    modifierFlags |= kCGEventFlagMaskCommand;
                    break;
                case "CTRL" or "LCTRL" or "RCTRL":
                    modifierFlags |= kCGEventFlagMaskControl;
                    break;
                case "ALT" or "OPTION" or "LALT" or "RALT":
                    modifierFlags |= kCGEventFlagMaskAlternate;
                    break;
                case "SHIFT" or "LSHIFT" or "RSHIFT":
                    modifierFlags |= kCGEventFlagMaskShift;
                    break;
            }

            resolvedKeyCodes.Add(vk);
        }

        for (int i = 0; i < resolvedKeyCodes.Count; i++)
        {
            PostVirtualKey(resolvedKeyCodes[i], keyDown: true, flags: modifierFlags);
        }

        for (int i = resolvedKeyCodes.Count - 1; i >= 0; i--)
        {
            PostVirtualKey(resolvedKeyCodes[i], keyDown: false, flags: i == 0 ? 0UL : modifierFlags);
        }

        return true;
    }

    public void SendMediaKey(int nxKeyType)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        PostSystemMediaKey(nxKeyType, isDown: true);
        PostSystemMediaKey(nxKeyType, isDown: false);
    }

    public bool TouchTap(double normX, double normY, int monitorIndex, string button, bool doubleTap)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        CGPoint pt = ResolveMonitorNormalizedPoint(normX, normY, monitorIndex);
        PostMouseEvent(kCGEventMouseMoved, pt, kCGMouseButtonLeft, clickCount: 0);
        return PostButtonActionAt(pt, button, "click", doubleClick: doubleTap);
    }

    public bool TouchDown(double normX, double normY, int monitorIndex, string button)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        CGPoint pt = ResolveMonitorNormalizedPoint(normX, normY, monitorIndex);
        PostMouseEvent(kCGEventMouseMoved, pt, kCGMouseButtonLeft, clickCount: 0);
        return PostButtonActionAt(pt, button, "down", doubleClick: false);
    }

    public void TouchMove(double normX, double normY, int monitorIndex)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        CGPoint pt = ResolveMonitorNormalizedPoint(normX, normY, monitorIndex);
        uint moveType = _isLeftDown
            ? kCGEventLeftMouseDragged
            : (_isRightDown ? kCGEventRightMouseDragged : kCGEventMouseMoved);
        uint btn = _isRightDown ? kCGMouseButtonRight : kCGMouseButtonLeft;
        PostMouseEvent(moveType, pt, btn, clickCount: 0);
    }

    public bool TouchUp(double normX, double normY, int monitorIndex, string button)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        CGPoint pt = ResolveMonitorNormalizedPoint(normX, normY, monitorIndex);
        return PostButtonActionAt(pt, button, "up", doubleClick: false);
    }

    public void TouchScroll(double normX, double normY, int monitorIndex, double dx, double dy)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        CGPoint pt = ResolveMonitorNormalizedPoint(normX, normY, monitorIndex);
        PostMouseEvent(kCGEventMouseMoved, pt, kCGMouseButtonLeft, clickCount: 0);
        MouseScroll(dx, dy);
    }

    private bool PostButtonActionAt(CGPoint pos, string button, string action, bool doubleClick)
    {
        (uint downType, uint upType, uint cgBtn) = (button ?? "left").Trim().ToLowerInvariant() switch
        {
            "left" => (kCGEventLeftMouseDown, kCGEventLeftMouseUp, kCGMouseButtonLeft),
            "right" => (kCGEventRightMouseDown, kCGEventRightMouseUp, kCGMouseButtonRight),
            "middle" => (kCGEventOtherMouseDown, kCGEventOtherMouseUp, kCGMouseButtonCenter),
            _ => (0u, 0u, 0u)
        };

        if (downType == 0)
        {
            return false;
        }

        string act = (action ?? "click").Trim().ToLowerInvariant();
        if (act is "click" or "down")
        {
            if (cgBtn == kCGMouseButtonLeft) _isLeftDown = true;
            if (cgBtn == kCGMouseButtonRight) _isRightDown = true;
            PostMouseEvent(downType, pos, cgBtn, clickCount: 1);
        }

        if (act is "click" or "up")
        {
            if (cgBtn == kCGMouseButtonLeft) _isLeftDown = false;
            if (cgBtn == kCGMouseButtonRight) _isRightDown = false;
            PostMouseEvent(upType, pos, cgBtn, clickCount: 1);
        }

        if (act == "click" && doubleClick)
        {
            PostMouseEvent(downType, pos, cgBtn, clickCount: 2);
            PostMouseEvent(upType, pos, cgBtn, clickCount: 2);
        }

        return act is "click" or "down" or "up";
    }

    private static void PostMouseEvent(uint eventType, CGPoint pos, uint button, long clickCount)
    {
        IntPtr ev = CGEventCreateMouseEvent(IntPtr.Zero, eventType, pos, button);
        if (ev == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (clickCount > 0)
            {
                CGEventSetIntegerValueField(ev, kCGMouseEventClickState, clickCount);
            }
            CGEventPost(kCGHIDEventTap, ev);
        }
        finally
        {
            CFRelease(ev);
        }
    }

    private static void PostVirtualKey(ushort vk, bool keyDown, ulong flags)
    {
        IntPtr ev = CGEventCreateKeyboardEvent(IntPtr.Zero, vk, keyDown);
        if (ev == IntPtr.Zero)
        {
            return;
        }

        try
        {
            CGEventSetFlags(ev, flags);
            CGEventPost(kCGHIDEventTap, ev);
        }
        finally
        {
            CFRelease(ev);
        }
    }

    private static void PostSystemMediaKey(int nxKeyType, bool isDown)
    {
        try
        {
            IntPtr nsEventClass = objc_getClass("NSEvent");
            if (nsEventClass == IntPtr.Zero)
            {
                return;
            }

            IntPtr createSel = sel_registerName("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:");
            IntPtr cgEventSel = sel_registerName("CGEvent");

            int keyFlags = (isDown ? 0x0A : 0x0B) << 8;
            nint data1 = (nxKeyType << 16) | keyFlags;

            IntPtr nsEvent = objc_msgSend_OtherEvent(
                nsEventClass,
                createSel,
                14,
                new CGPoint(0, 0),
                (nuint)keyFlags,
                0.0,
                0,
                IntPtr.Zero,
                8,
                data1,
                -1);

            if (nsEvent != IntPtr.Zero)
            {
                IntPtr cgEv = objc_msgSend_NoArgs(nsEvent, cgEventSel);
                if (cgEv != IntPtr.Zero)
                {
                    CGEventPost(kCGHIDEventTap, cgEv);
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    public static uint[] GetActiveDisplays()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return [];
        }

        uint[] ids = new uint[16];
        int err = CGGetActiveDisplayList((uint)ids.Length, ids, out uint count);
        if (err != 0 || count == 0)
        {
            uint main = CGMainDisplayID();
            return main != 0 ? [main] : [];
        }

        return ids.Take((int)Math.Min(count, (uint)ids.Length)).ToArray();
    }

    private static CGPoint ResolveMonitorNormalizedPoint(double normX, double normY, int monitorIndex)
    {
        double cx = Math.Clamp(double.IsNaN(normX) ? 0.5 : normX, 0.0, 1.0);
        double cy = Math.Clamp(double.IsNaN(normY) ? 0.5 : normY, 0.0, 1.0);

        uint[] displays = GetActiveDisplays();
        uint targetDisplay = displays.Length > 0
            ? displays[monitorIndex >= 0 && monitorIndex < displays.Length ? monitorIndex : 0]
            : CGMainDisplayID();

        CGRect bounds = CGDisplayBounds(targetDisplay);
        double px = bounds.Origin.X + cx * Math.Max(1.0, bounds.Size.Width - 1.0);
        double py = bounds.Origin.Y + cy * Math.Max(1.0, bounds.Size.Height - 1.0);
        return new CGPoint(px, py);
    }

    private static CGPoint ClampPointToUnionBounds(CGPoint candidate)
    {
        uint[] displays = GetActiveDisplays();
        if (displays.Length == 0)
        {
            return candidate;
        }

        foreach (uint d in displays)
        {
            CGRect b = CGDisplayBounds(d);
            if (candidate.X >= b.Origin.X && candidate.X < b.Origin.X + b.Size.Width &&
                candidate.Y >= b.Origin.Y && candidate.Y < b.Origin.Y + b.Size.Height)
            {
                return candidate;
            }
        }

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (uint d in displays)
        {
            CGRect b = CGDisplayBounds(d);
            minX = Math.Min(minX, b.Origin.X);
            minY = Math.Min(minY, b.Origin.Y);
            maxX = Math.Max(maxX, b.Origin.X + b.Size.Width - 1);
            maxY = Math.Max(maxY, b.Origin.Y + b.Size.Height - 1);
        }

        return new CGPoint(
            Math.Clamp(candidate.X, minX, maxX),
            Math.Clamp(candidate.Y, minY, maxY));
    }
}
