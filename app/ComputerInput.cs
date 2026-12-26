using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Prism;

internal sealed record VisibleWindow(IntPtr Handle, uint Pid, string Title, string App, bool Minimized, bool Maximized);

/// <summary>Low-level Win32 input synthesis and window helpers used by the computer-use tools.</summary>
internal static class ComputerInput {
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion U; }

    delegate bool EnumProc(IntPtr hwnd, IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint attach, uint attachTo, bool join);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] static extern short VkKeyScan(char ch);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);

    const int SW_MAXIMIZE = 3, SW_MINIMIZE = 6, SW_RESTORE = 9;
    const uint INPUT_MOUSE = 0, INPUT_KEYBOARD = 1;
    const uint MOUSEEVENTF_MOVE = 0x0001, MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004,
        MOUSEEVENTF_RIGHTDOWN = 0x0008, MOUSEEVENTF_RIGHTUP = 0x0010, MOUSEEVENTF_MIDDLEDOWN = 0x0020,
        MOUSEEVENTF_MIDDLEUP = 0x0040, MOUSEEVENTF_WHEEL = 0x0800, MOUSEEVENTF_HWHEEL = 0x1000,
        MOUSEEVENTF_ABSOLUTE = 0x8000, MOUSEEVENTF_VIRTUALDESK = 0x4000;
    const uint KEYEVENTF_EXTENDEDKEY = 0x0001, KEYEVENTF_KEYUP = 0x0002, KEYEVENTF_UNICODE = 0x0004, KEYEVENTF_SCANCODE = 0x0008;
    const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;

    static void Send(params INPUT[] inputs) {
        if (inputs.Length == 0) return;
        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
            throw new InvalidOperationException(T("Windows 没有接受模拟输入（可能被更高权限的窗口拦截）。", "Windows did not accept the simulated input (it may be blocked by a higher-privilege window)."));
    }

    static void Mouse(uint flags, int dx = 0, int dy = 0, uint data = 0) =>
        Send(new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } } });

    // Convert physical screen pixels to the 0..65535 virtual-desktop coordinate space.
    static (int x, int y) Absolute(int x, int y) {
        int left = GetSystemMetrics(SM_XVIRTUALSCREEN), top = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int width = Math.Max(2, GetSystemMetrics(SM_CXVIRTUALSCREEN)), height = Math.Max(2, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        return (Math.Clamp((int)Math.Round((x - left) * 65535.0 / (width - 1)), 0, 65535),
                Math.Clamp((int)Math.Round((y - top) * 65535.0 / (height - 1)), 0, 65535));
    }

    static void MoveAbsolute(int x, int y) {
        var (ax, ay) = Absolute(x, y);
        Mouse(MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK, ax, ay);
    }

    public static (int Left, int Top, int Width, int Height) VirtualScreen() =>
        (GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN), GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));

    public static bool InVirtualScreen(int x, int y) {
        var (l, t, w, h) = VirtualScreen();
        return x >= l && y >= t && x < l + w && y < t + h;
    }

    /// <summary>Move the cursor along a short eased path, then send clicks.</summary>
    public static void Click(int x, int y, int count, string button, Action verify) {
        if (!InVirtualScreen(x, y)) throw new InvalidOperationException(T("坐标超出屏幕范围。", "Coordinates are outside the screen."));
        var (curX, curY) = Cursor();
        int steps = Math.Min(8, Math.Max(2, (int)(Math.Sqrt((x - curX) * (x - curX) + (y - curY) * (y - curY)) / 180)));
        for (int i = 1; i <= steps; i++) {
            double t = i / (double)steps, ease = t * t * (3 - 2 * t);
            MoveAbsolute((int)Math.Round(curX + (x - curX) * ease), (int)Math.Round(curY + (y - curY) * ease));
            if (i < steps) Thread.Sleep(6);
        }
        Thread.Sleep(18);
        bool right = button == "right";
        uint down = right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN, up = right ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;
        for (int i = 0; i < Math.Clamp(count, 1, 2); i++) {
            verify();
            Mouse(down); Thread.Sleep(22); Mouse(up);
            if (i + 1 < count) Thread.Sleep(70);
        }
    }

    public static void Drag(int x1, int y1, int x2, int y2, Action verify) {
        if (!InVirtualScreen(x1, y1) || !InVirtualScreen(x2, y2)) throw new InvalidOperationException(T("坐标超出屏幕范围。", "Coordinates are outside the screen."));
        MoveAbsolute(x1, y1); Thread.Sleep(30);
        verify();
        Mouse(MOUSEEVENTF_LEFTDOWN);
        try{
            Thread.Sleep(35);
            const int steps=12;
            for(int i=1;i<=steps;i++){
                verify();
                double t=i/(double)steps,ease=t*t*(3-2*t);
                MoveAbsolute((int)Math.Round(x1+(x2-x1)*ease),(int)Math.Round(y1+(y2-y1)*ease));
                Thread.Sleep(8);
            }
            Thread.Sleep(35);
        }finally{Mouse(MOUSEEVENTF_LEFTUP);}
    }

    public static void Move(int x, int y) {
        if (!InVirtualScreen(x, y)) throw new InvalidOperationException(T("坐标超出屏幕范围。", "Coordinates are outside the screen."));
        var (curX, curY) = Cursor();
        const int steps = 8;
        for (int i = 1; i <= steps; i++) {
            double t = i / (double)steps;
            MoveAbsolute((int)Math.Round(curX + (x - curX) * t), (int)Math.Round(curY + (y - curY) * t));
            Thread.Sleep(5);
        }
    }

    public static void Wheel(int x, int y, int notches, bool horizontal, Action verify) {
        if (!InVirtualScreen(x, y)) throw new InvalidOperationException(T("坐标超出屏幕范围。", "Coordinates are outside the screen."));
        MoveAbsolute(x, y); Thread.Sleep(25);
        verify();
        int delta = Math.Clamp(notches, -30, 30) * 120;
        if (horizontal) Mouse(MOUSEEVENTF_HWHEEL, data: unchecked((uint)delta));
        else Mouse(MOUSEEVENTF_WHEEL, data: unchecked((uint)delta));
    }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT point);
    static (int x, int y) Cursor() => GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);

    /// <summary>Type arbitrary Unicode text through KEYEVENTF_UNICODE (works for Chinese, emoji and independent of IME state).</summary>
    public static void TypeText(string text,Action? verify=null) {
        var events = new List<INPUT>(Math.Min(256, text.Length * 2));
        foreach (char ch in text.Replace("\r\n", "\n").Replace('\r', '\n')) {
            // Literal text must never synthesize a submit key. Only submit=true
            // requests an actual Enter, after checking the window and focus.
            if (ch < 0x20 && ch != '\t' && ch != '\n') continue;
            events.Add(new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } });
            events.Add(new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } });
            if (events.Count >= 64) Flush(events,verify);
        }
        Flush(events,verify);
    }

    static void Flush(List<INPUT> events,Action? verify) {
        if (events.Count == 0) return;
        verify?.Invoke();
        Send(events.ToArray());
        events.Clear();
        Thread.Sleep(4);
    }

    // Shared scan/virtual-key event.
    static INPUT KeyInput(ushort vk, bool up) {
        uint scan = MapVirtualKey(vk, 0);
        bool extended = IsExtended(vk);
        if (scan != 0)
            return new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = (ushort)scan, dwFlags = KEYEVENTF_SCANCODE | (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (up ? KEYEVENTF_KEYUP : 0) } } };
        return new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (up ? KEYEVENTF_KEYUP : 0) } } };
    }

    static bool IsExtended(ushort vk) => vk is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2C or 0x2D or 0x2E
        or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5;

    static readonly Dictionary<string, ushort> Names = new(StringComparer.OrdinalIgnoreCase) {
        ["enter"] = 0x0D, ["return"] = 0x0D, ["esc"] = 0x1B, ["escape"] = 0x1B, ["tab"] = 0x09, ["space"] = 0x20,
        ["backspace"] = 0x08, ["back"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D,
        ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pgup"] = 0x21, ["pagedown"] = 0x22, ["pgdn"] = 0x22,
        ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27, ["arrowup"] = 0x26, ["arrowdown"] = 0x28,
        ["arrowleft"] = 0x25, ["arrowright"] = 0x27, ["capslock"] = 0x14, ["numlock"] = 0x90, ["scrolllock"] = 0x91,
        ["printscreen"] = 0x2C, ["prtsc"] = 0x2C, ["pause"] = 0x13, ["apps"] = 0x5D, ["menu"] = 0x5D,
        ["win"] = 0x5B, ["lwin"] = 0x5B, ["rwin"] = 0x5C, ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10,
        ["alt"] = 0x12, ["spacebar"] = 0x20, ["plus"] = 0xBB, ["minus"] = 0xBD, ["comma"] = 0xBC, ["period"] = 0xBE,
        ["slash"] = 0xBF, ["backslash"] = 0xDC, ["semicolon"] = 0xBA, ["quote"] = 0xDE, ["bracketleft"] = 0xDB,
        ["bracketright"] = 0xDD, ["grave"] = 0xC0, ["equal"] = 0xBB
    };
    static readonly HashSet<string> Modifiers = new() { "ctrl", "control", "shift", "alt", "win", "lwin", "rwin" };

    static ushort VirtualKey(string token) {
        if (token.Length == 1) {
            char ch = token[0];
            if (ch is >= 'a' and <= 'z') return (ushort)(char.ToUpperInvariant(ch));
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9') return ch;
            short scan = VkKeyScan(ch);
            if (scan != -1) return (ushort)(scan & 0xff);
        }
        if (Names.TryGetValue(token, out var vk)) return vk;
        if (token.Length is >= 2 and <= 3 && token[0] is 'f' or 'F' && int.TryParse(token[1..], out int n) && n is >= 1 and <= 24)
            return (ushort)(0x70 + n - 1);
        throw new InvalidDataException(T($"无法识别的按键：{token}", $"Unknown key: {token}"));
    }

    // Keys such as "?" or "+" need an implicit shift on the current layout.
    static bool NeedsShift(string token, ushort vk) {
        if (token.Length != 1) return false;
        char ch = token[0];
        if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9' or >= 'a' and <= 'z') return false;
        short scan = VkKeyScan(ch);
        return scan != -1 && (scan & 0x100) != 0;
    }

    /// <summary>Press a key or combination such as "ctrl+shift+t", "alt+tab" or "enter".</summary>
    public static void PressCombo(string combo) {
        if (string.IsNullOrWhiteSpace(combo)) throw new InvalidDataException(T("请提供按键。", "Provide a key or key combination."));
        if (combo.Length > 80) throw new InvalidDataException(T("按键组合过长。", "Key combination is too long."));
        var raw = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (raw.Length == 0) throw new InvalidDataException(T("请提供按键。", "Provide a key or key combination."));
        // Allow "ctrl++" meaning ctrl and the plus key.
        var tokens = raw.ToList();
        if (combo.TrimEnd().EndsWith("++", StringComparison.Ordinal)) tokens.Add("+");

        // A single non-ASCII character is literal text, not a combination.
        if (tokens.Count == 1 && tokens[0].Length == 1 && tokens[0][0] > 0x7F) { TypeText(tokens[0]); return; }

        var mods = new List<ushort>();
        bool implicitShift = false;
        foreach (var token in tokens) {
            if (Modifiers.Contains(token)) {
                var vk = VirtualKey(token == "control" ? "ctrl" : token);
                if (!mods.Contains(vk)) mods.Add(vk);
            }
        }
        var keys = new List<ushort>();
        foreach (var token in tokens) {
            if (Modifiers.Contains(token)) continue;
            var vk = VirtualKey(token);
            if (!keys.Contains(vk)) keys.Add(vk);
            if (NeedsShift(token, vk)) implicitShift = true;
        }
        if (implicitShift && !mods.Contains(0x10)) mods.Add(0x10);
        if (keys.Count == 0) keys.AddRange(mods); // e.g. "win" or "ctrl+shift" alone
        var downEvents = new List<INPUT>();
        var upEvents = new List<INPUT>();
        foreach (var m in mods) { if (keys.Contains(m) && keys.Count == mods.Count) continue; downEvents.Add(KeyInput(m, false)); }
        if (keys.Count == mods.Count && mods.Count > 0 && tokens.All(t => Modifiers.Contains(t))) {
            // Pure modifier combination: press and release each modifier itself.
            downEvents.Clear(); upEvents.Clear();
            foreach (var m in mods) { downEvents.Add(KeyInput(m, false)); upEvents.Insert(0, KeyInput(m, true)); }
        } else {
            foreach (var k in keys) downEvents.Add(KeyInput(k, false));
            foreach (var k in keys.AsEnumerable().Reverse()) upEvents.Add(KeyInput(k, true));
            foreach (var m in mods.AsEnumerable().Reverse()) upEvents.Add(KeyInput(m, true));
        }
        Send(downEvents.ToArray());
        Thread.Sleep(28);
        Send(upEvents.ToArray());
        Thread.Sleep(12);
    }

    /// <summary>True when the window is now in the foreground.</summary>
    public static bool EnsureForeground(IntPtr hwnd) {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        if (GetForegroundWindow() == hwnd) return true;
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);
        bool ok = SetForegroundWindow(hwnd) || BringWindowToTop(hwnd);
        if (GetForegroundWindow() == hwnd) { Thread.Sleep(40); return true; }
        // Windows can refuse foreground changes from a background process. Attach to the
        // current foreground thread briefly and retry, which works for same-desktop windows.
        var fg = GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
        uint self = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != self && AttachThreadInput(self, fgThread, true);
        try { ok = SetForegroundWindow(hwnd) || ok; BringWindowToTop(hwnd); }
        finally { if (attached) AttachThreadInput(self, fgThread, false); }
        Thread.Sleep(70);
        return GetForegroundWindow() == hwnd;
    }

    public static void Minimize(IntPtr hwnd) { if (!ShowWindowAsync(hwnd, SW_MINIMIZE)) throw new InvalidOperationException(T("Windows 未能最小化该窗口。", "Windows could not minimize the window.")); }
    public static void Maximize(IntPtr hwnd) { if (!ShowWindowAsync(hwnd, SW_MAXIMIZE)) throw new InvalidOperationException(T("Windows 未能最大化该窗口。", "Windows could not maximize the window.")); }
    public static void Restore(IntPtr hwnd) { if (!ShowWindowAsync(hwnd, SW_RESTORE)) throw new InvalidOperationException(T("Windows 未能还原该窗口。", "Windows could not restore the window.")); }

    public static bool IsAlive(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindow(hwnd) && IsWindowVisible(hwnd);

    /// <summary>Center of a window's client area in physical screen pixels.</summary>
    public static (int x, int y) WindowCenter(IntPtr hwnd) {
        if (GetWindowRect(hwnd, out var r)) {
            int x = (r.Left + r.Right) / 2, y = (r.Top + r.Bottom) / 2;
            if (InVirtualScreen(x, y)) return (x, y);
        }
        throw new InvalidOperationException(T("窗口中心不在屏幕内。","The window center is off screen."));
    }

    /// <summary>Top-level windows that a person could switch to, in z-order (topmost first).</summary>
    public static List<VisibleWindow> Windows(int excludePid) {
        var result = new List<VisibleWindow>();
        const int exStyle = -20, toolWindow = 0x80, noActivate = 0x08000000, cloaked = 14;
        EnumWindows((hwnd, _) => {
            if (!IsWindowVisible(hwnd)) return true;
            if (GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid == 0 || pid == excludePid) return true;
            if ((GetWindowLong(hwnd, exStyle) & (toolWindow | noActivate)) != 0) return true;
            if (DwmGetWindowAttribute(hwnd, cloaked, out int hidden, sizeof(int)) == 0 && hidden != 0) return true;
            var title = new StringBuilder(512);
            if (GetWindowText(hwnd, title, title.Capacity) <= 0) return true;
            string text = title.ToString();
            if (text is "Program Manager" or "Windows 输入体验" or "Windows Input Experience") return true;
            if (!GetWindowRect(hwnd, out var rect) || rect.Right - rect.Left < 40 || rect.Bottom - rect.Top < 24) return true;
            string app = "";
            try { app = Process.GetProcessById((int)pid).ProcessName; } catch { }
            if (app is "TextInputHost") return true;
            result.Add(new VisibleWindow(hwnd, pid, text, app, IsIconic(hwnd), IsZoomed(hwnd)));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public static IntPtr Foreground => GetForegroundWindow();

    public static IntPtr RootWindowAt(int x, int y) {
        var h = WindowFromPoint(new POINT { X = x, Y = y });
        if (h == IntPtr.Zero) return IntPtr.Zero;
        var root = GetAncestor(h, 2); // GA_ROOT
        return root != IntPtr.Zero ? root : h;
    }
}
