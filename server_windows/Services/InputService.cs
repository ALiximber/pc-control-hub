using System.Runtime.InteropServices;

namespace PcControlServer.Services;

public sealed class InputService
{
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x01000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    public const ushort VK_MEDIA_NEXT_TRACK = 0xB0;
    public const ushort VK_MEDIA_PREV_TRACK = 0xB1;
    public const ushort VK_MEDIA_PLAY_PAUSE = 0xB3;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    private static readonly int InputStructSize = Marshal.SizeOf<INPUT>();

    private readonly object _accumLock = new();
    private double _remMoveX;
    private double _remMoveY;
    private double _remScrollX;
    private double _remScrollY;

    private readonly object _heldKeysLock = new();
    private readonly HashSet<(ushort Vk, bool Extended)> _heldKeys = [];

    private static readonly Dictionary<string, (ushort Vk, bool Extended)> KeyMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CTRL"] = (0xA2, false),
        ["LCTRL"] = (0xA2, false),
        ["RCTRL"] = (0xA3, true),
        ["ALT"] = (0xA4, false),
        ["LALT"] = (0xA4, false),
        ["RALT"] = (0xA5, true),
        ["SHIFT"] = (0xA0, false),
        ["LSHIFT"] = (0xA0, false),
        ["RSHIFT"] = (0xA1, false),
        ["WIN"] = (0x5B, true),
        ["CMD"] = (0x5B, true),
        ["LWIN"] = (0x5B, true),
        ["RWIN"] = (0x5C, true),

        ["ESC"] = (0x1B, false),
        ["ESCAPE"] = (0x1B, false),
        ["TAB"] = (0x09, false),
        ["ENTER"] = (0x0D, false),
        ["RETURN"] = (0x0D, false),
        ["SPACE"] = (0x20, false),
        ["BACKSPACE"] = (0x08, false),
        ["CAPSLOCK"] = (0x14, false),
        ["PRTSC"] = (0x2C, true),
        ["APPS"] = (0x5D, true),
        ["MENU"] = (0x5D, true),

        ["INSERT"] = (0x2D, true),
        ["INS"] = (0x2D, true),
        ["DELETE"] = (0x2E, true),
        ["DEL"] = (0x2E, true),
        ["HOME"] = (0x24, true),
        ["END"] = (0x23, true),
        ["PGUP"] = (0x21, true),
        ["PAGEUP"] = (0x21, true),
        ["PGDN"] = (0x22, true),
        ["PAGEDOWN"] = (0x22, true),

        ["LEFT"] = (0x25, true),
        ["UP"] = (0x26, true),
        ["RIGHT"] = (0x27, true),
        ["DOWN"] = (0x28, true),

        ["F1"] = (0x70, false),
        ["F2"] = (0x71, false),
        ["F3"] = (0x72, false),
        ["F4"] = (0x73, false),
        ["F5"] = (0x74, false),
        ["F6"] = (0x75, false),
        ["F7"] = (0x76, false),
        ["F8"] = (0x77, false),
        ["F9"] = (0x78, false),
        ["F10"] = (0x79, false),
        ["F11"] = (0x7A, false),
        ["F12"] = (0x7B, false),

        // Full PC Keyboard OEM / Symbol keys (US standard virtual key codes)
        ["SEMICOLON"] = (0xBA, false),
        [";"] = (0xBA, false),
        ["EQUALS"] = (0xBB, false),
        ["="] = (0xBB, false),
        ["COMMA"] = (0xBC, false),
        [","] = (0xBC, false),
        ["MINUS"] = (0xBD, false),
        ["-"] = (0xBD, false),
        ["PERIOD"] = (0xBE, false),
        ["."] = (0xBE, false),
        ["SLASH"] = (0xBF, false),
        ["/"] = (0xBF, false),
        ["GRAVE"] = (0xC0, false),
        ["`"] = (0xC0, false),
        ["LBRACKET"] = (0xDB, false),
        ["["] = (0xDB, false),
        ["BACKSLASH"] = (0xDC, false),
        ["\\"] = (0xDC, false),
        ["RBRACKET"] = (0xDD, false),
        ["]"] = (0xDD, false),
        ["QUOTE"] = (0xDE, false),
        ["'"] = (0xDE, false)
    };

    public void MoveMouseRelative(double dx, double dy)
    {
        if (double.IsNaN(dx) || double.IsNaN(dy) || double.IsInfinity(dx) || double.IsInfinity(dy))
        {
            return;
        }

        int moveX;
        int moveY;
        lock (_accumLock)
        {
            _remMoveX += dx;
            _remMoveY += dy;
            moveX = (int)Math.Truncate(_remMoveX);
            moveY = (int)Math.Truncate(_remMoveY);
            _remMoveX -= moveX;
            _remMoveY -= moveY;
        }

        if (moveX == 0 && moveY == 0)
        {
            return;
        }

        INPUT[] inputs =
        [
            new INPUT
            {
                type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        dx = moveX,
                        dy = moveY,
                        dwFlags = MOUSEEVENTF_MOVE
                    }
                }
            }
        ];

        _ = SendInput(1, inputs, InputStructSize);
    }

    public bool MouseClick(string button, string action)
    {
        (uint downFlag, uint upFlag) = button.ToLowerInvariant() switch
        {
            "left" => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
            "right" => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
            "middle" => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
            _ => (0u, 0u)
        };

        if (downFlag == 0)
        {
            return false;
        }

        List<INPUT> inputs = new(2);
        string normalizedAction = action.ToLowerInvariant();
        if (normalizedAction is "click" or "down")
        {
            inputs.Add(CreateMouseFlagInput(downFlag));
        }

        if (normalizedAction is "click" or "up")
        {
            inputs.Add(CreateMouseFlagInput(upFlag));
        }

        if (inputs.Count == 0)
        {
            return false;
        }

        INPUT[] arr = inputs.ToArray();
        _ = SendInput((uint)arr.Length, arr, InputStructSize);
        return true;
    }

    public void MouseScroll(double dx, double dy)
    {
        if (double.IsNaN(dx) || double.IsNaN(dy) || double.IsInfinity(dx) || double.IsInfinity(dy))
        {
            return;
        }

        int wheelX;
        int wheelY;
        lock (_accumLock)
        {
            _remScrollX += dx;
            _remScrollY += dy;
            wheelX = (int)Math.Truncate(_remScrollX);
            wheelY = (int)Math.Truncate(_remScrollY);
            _remScrollX -= wheelX;
            _remScrollY -= wheelY;
        }

        List<INPUT> inputs = new(2);
        if (wheelY != 0)
        {
            inputs.Add(new INPUT
            {
                type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        mouseData = unchecked((uint)wheelY),
                        dwFlags = MOUSEEVENTF_WHEEL
                    }
                }
            });
        }

        if (wheelX != 0)
        {
            inputs.Add(new INPUT
            {
                type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        mouseData = unchecked((uint)wheelX),
                        dwFlags = MOUSEEVENTF_HWHEEL
                    }
                }
            });
        }

        if (inputs.Count > 0)
        {
            INPUT[] arr = inputs.ToArray();
            _ = SendInput((uint)arr.Length, arr, InputStructSize);
        }
    }

    public void SendTextUnicode(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        List<INPUT> inputs = new(text.Length * 2);
        foreach (char ch in text)
        {
            if (ch == '\r')
            {
                continue;
            }

            if (ch == '\n')
            {
                inputs.Add(CreateVkInput(0x0D, extended: false, keyUp: false));
                inputs.Add(CreateVkInput(0x0D, extended: false, keyUp: true));
                continue;
            }

            inputs.Add(new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = KEYEVENTF_UNICODE
                    }
                }
            });
            inputs.Add(new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = ch,
                        dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP
                    }
                }
            });
        }

        if (inputs.Count > 0)
        {
            INPUT[] arr = inputs.ToArray();
            _ = SendInput((uint)arr.Length, arr, InputStructSize);
        }
    }

    public bool SendKeyAction(string rawKey, string rawAction)
    {
        string key = (rawKey ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(key) || !TryResolveVirtualKey(key, out ushort vk, out bool extended))
        {
            return false;
        }

        string action = (rawAction ?? "press").Trim().ToLowerInvariant();
        switch (action)
        {
            case "down":
                lock (_heldKeysLock)
                {
                    _heldKeys.Add((vk, extended));
                }
                INPUT[] downArr = [CreateVkInput(vk, extended, keyUp: false)];
                _ = SendInput(1, downArr, InputStructSize);
                return true;

            case "up":
                lock (_heldKeysLock)
                {
                    _heldKeys.Remove((vk, extended));
                }
                INPUT[] upArr = [CreateVkInput(vk, extended, keyUp: true)];
                _ = SendInput(1, upArr, InputStructSize);
                return true;

            case "press":
                INPUT[] pressArr =
                [
                    CreateVkInput(vk, extended, keyUp: false),
                    CreateVkInput(vk, extended, keyUp: true)
                ];
                _ = SendInput(2, pressArr, InputStructSize);
                return true;

            default:
                return false;
        }
    }

    public void ReleaseAllHeldKeys()
    {
        List<(ushort Vk, bool Extended)> toRelease;
        lock (_heldKeysLock)
        {
            if (_heldKeys.Count == 0)
            {
                return;
            }
            toRelease = _heldKeys.ToList();
            _heldKeys.Clear();
        }

        INPUT[] arr = toRelease
            .Select(k => CreateVkInput(k.Vk, k.Extended, keyUp: true))
            .ToArray();
        _ = SendInput((uint)arr.Length, arr, InputStructSize);
    }

    public bool SendKeyCombo(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0)
        {
            return false;
        }

        List<(ushort Vk, bool Extended)> resolved = new(keys.Count);
        foreach (string rawKey in keys)
        {
            string key = rawKey.Trim();
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            if (TryResolveVirtualKey(key, out ushort vk, out bool extended))
            {
                resolved.Add((vk, extended));
            }
            else
            {
                return false;
            }
        }

        if (resolved.Count == 0)
        {
            return false;
        }

        List<INPUT> inputs = new(resolved.Count * 2);
        for (int i = 0; i < resolved.Count; i++)
        {
            var (vk, ext) = resolved[i];
            inputs.Add(CreateVkInput(vk, ext, keyUp: false));
        }

        for (int i = resolved.Count - 1; i >= 0; i--)
        {
            var (vk, ext) = resolved[i];
            inputs.Add(CreateVkInput(vk, ext, keyUp: true));
        }

        INPUT[] arr = inputs.ToArray();
        _ = SendInput((uint)arr.Length, arr, InputStructSize);
        return true;
    }

    public void SendMediaKey(ushort mediaVk)
    {
        INPUT[] inputs =
        [
            CreateVkInput(mediaVk, extended: true, keyUp: false),
            CreateVkInput(mediaVk, extended: true, keyUp: true)
        ];
        _ = SendInput((uint)inputs.Length, inputs, InputStructSize);
    }

    public bool TouchTap(double normX, double normY, int monitorIndex, string button, bool doubleTap)
    {
        (uint downFlag, uint upFlag) = ResolveButtonFlags(button);
        if (downFlag == 0)
        {
            return false;
        }

        INPUT moveInput = CreateAbsoluteMoveInput(normX, normY, monitorIndex);
        List<INPUT> inputs = new(doubleTap ? 5 : 3)
        {
            moveInput,
            CreateMouseFlagInput(downFlag),
            CreateMouseFlagInput(upFlag)
        };

        if (doubleTap)
        {
            inputs.Add(CreateMouseFlagInput(downFlag));
            inputs.Add(CreateMouseFlagInput(upFlag));
        }

        INPUT[] arr = inputs.ToArray();
        _ = SendInput((uint)arr.Length, arr, InputStructSize);
        return true;
    }

    public bool TouchDown(double normX, double normY, int monitorIndex, string button)
    {
        (uint downFlag, _) = ResolveButtonFlags(button);
        if (downFlag == 0)
        {
            return false;
        }

        INPUT[] arr =
        [
            CreateAbsoluteMoveInput(normX, normY, monitorIndex),
            CreateMouseFlagInput(downFlag)
        ];
        _ = SendInput((uint)arr.Length, arr, InputStructSize);
        return true;
    }

    public void TouchMove(double normX, double normY, int monitorIndex)
    {
        INPUT[] arr =
        [
            CreateAbsoluteMoveInput(normX, normY, monitorIndex)
        ];
        _ = SendInput(1, arr, InputStructSize);
    }

    public bool TouchUp(double normX, double normY, int monitorIndex, string button)
    {
        (_, uint upFlag) = ResolveButtonFlags(button);
        if (upFlag == 0)
        {
            return false;
        }

        INPUT[] arr =
        [
            CreateAbsoluteMoveInput(normX, normY, monitorIndex),
            CreateMouseFlagInput(upFlag)
        ];
        _ = SendInput((uint)arr.Length, arr, InputStructSize);
        return true;
    }

    public void TouchScroll(double normX, double normY, int monitorIndex, double dx, double dy)
    {
        TouchMove(normX, normY, monitorIndex);
        MouseScroll(dx, dy);
    }

    private static (uint Down, uint Up) ResolveButtonFlags(string button) =>
        (button ?? "left").Trim().ToLowerInvariant() switch
        {
            "left" => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
            "right" => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
            "middle" => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
            _ => (0u, 0u)
        };

    private static INPUT CreateAbsoluteMoveInput(double normX, double normY, int monitorIndex)
    {
        double clampedX = Math.Clamp(double.IsNaN(normX) ? 0.5 : normX, 0.0, 1.0);
        double clampedY = Math.Clamp(double.IsNaN(normY) ? 0.5 : normY, 0.0, 1.0);

        Screen[] screens = Screen.AllScreens;
        Rectangle monitorBounds;
        if (screens.Length == 0)
        {
            monitorBounds = SystemInformation.VirtualScreen;
        }
        else
        {
            int safeIndex = monitorIndex >= 0 && monitorIndex < screens.Length ? monitorIndex : 0;
            monitorBounds = screens[safeIndex].Bounds;
        }

        Rectangle virtualScreen = SystemInformation.VirtualScreen;
        int vWidth = Math.Max(1, virtualScreen.Width - 1);
        int vHeight = Math.Max(1, virtualScreen.Height - 1);

        double targetPixelX = monitorBounds.Left + clampedX * Math.Max(1, monitorBounds.Width - 1);
        double targetPixelY = monitorBounds.Top + clampedY * Math.Max(1, monitorBounds.Height - 1);

        int absX = (int)Math.Round((targetPixelX - virtualScreen.Left) * 65535.0 / vWidth);
        int absY = (int)Math.Round((targetPixelY - virtualScreen.Top) * 65535.0 / vHeight);

        absX = Math.Clamp(absX, 0, 65535);
        absY = Math.Clamp(absY, 0, 65535);

        return new INPUT
        {
            type = INPUT_MOUSE,
            U = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = absX,
                    dy = absY,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK
                }
            }
        };
    }

    private static bool TryResolveVirtualKey(string key, out ushort vk, out bool extended)
    {
        if (KeyMap.TryGetValue(key, out var mapped))
        {
            vk = mapped.Vk;
            extended = mapped.Extended;
            return true;
        }

        if (key.Length == 1)
        {
            char upper = char.ToUpperInvariant(key[0]);
            if (upper is >= 'A' and <= 'Z')
            {
                vk = upper;
                extended = false;
                return true;
            }

            if (upper is >= '0' and <= '9')
            {
                vk = upper;
                extended = false;
                return true;
            }
        }

        vk = 0;
        extended = false;
        return false;
    }

    private static INPUT CreateMouseFlagInput(uint flags) => new()
    {
        type = INPUT_MOUSE,
        U = new InputUnion
        {
            mi = new MOUSEINPUT
            {
                dwFlags = flags
            }
        }
    };

    private static INPUT CreateVkInput(ushort vk, bool extended, bool keyUp)
    {
        uint flags = 0;
        if (extended)
        {
            flags |= KEYEVENTF_EXTENDEDKEY;
        }
        if (keyUp)
        {
            flags |= KEYEVENTF_KEYUP;
        }

        return new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = flags
                }
            }
        };
    }
}
