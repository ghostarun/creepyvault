using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CreepyVault;

internal static class RiotAutoLogin
{
    public static async Task<SwitchResult> CompleteLoginAsync(
        string accountLabel,
        string username,
        byte[] passwordUtf8Owned,
        SecureClipboard clipboard,
        Func<IntPtr, bool> bringToFrontOnUiThread,
        Action<string> reportStatus,
        CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(username) || passwordUtf8Owned.Length == 0)
                return new SwitchResult(false, "Account needs both username and password saved for Riot auto-login.");

            return await CompleteLoginCoreAsync(
                accountLabel,
                username,
                passwordUtf8Owned,
                clipboard,
                bringToFrontOnUiThread,
                reportStatus,
                ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordUtf8Owned);
        }
    }

    private static async Task<SwitchResult> CompleteLoginCoreAsync(
        string accountLabel,
        string username,
        byte[] passwordUtf8,
        SecureClipboard clipboard,
        Func<IntPtr, bool> bringToFrontOnUiThread,
        Action<string> reportStatus,
        CancellationToken ct)
    {
        reportStatus("Waiting for Riot Client window...");

        IntPtr riotHwnd = IntPtr.Zero;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (LauncherGuard.FindActiveGameProcess() is { } game)
                return new SwitchResult(false, $"Aborted: {game} started.");

            riotHwnd = FindRiotClientWindow();
            if (riotHwnd != IntPtr.Zero && IsRiotWindowReady(riotHwnd))
                break;

            await Task.Delay(200, ct);
        }

        if (riotHwnd == IntPtr.Zero)
            return new SwitchResult(false, "Timed out waiting for Riot Client window.");

        // Allow Riot Client Chromium sign-in UI to finish initial render
        await Task.Delay(1800, ct);

        if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
            return new SwitchResult(false, $"Aborted: {activeGame} started.");

        reportStatus($"Entering Riot username for {accountLabel}...");
        if (!bringToFrontOnUiThread(riotHwnd) || !IsRiotForeground(riotHwnd))
            return new SwitchResult(false, "Could not focus Riot Client — use Copy Login / Copy Pass manually.");

        // Step 1: Click Username box on Riot Client's left sign-in column (16% W, 31% H), Ctrl+A, Ctrl+V
        if (!clipboard.CopySecretText(username))
            return new SwitchResult(false, "Could not open clipboard for Riot username.");

        try
        {
            ClickClientPoint(riotHwnd, 0.16, 0.31);
            await Task.Delay(140, ct);
            if (!IsRiotForeground(riotHwnd))
                return new SwitchResult(false, "Focus left Riot Client — aborted.");

            SendCtrlKey(VkA);
            await Task.Delay(60, ct);
            SendCtrlKey(VkV);
            await Task.Delay(140, ct);
            SendKey(VkTab);
            await Task.Delay(120, ct);
        }
        finally
        {
            clipboard.ClearIfOwned();
        }

        if (LauncherGuard.FindActiveGameProcess() is { } game2)
            return new SwitchResult(false, $"Aborted: {game2} started.");

        if (!IsRiotForeground(riotHwnd))
            return new SwitchResult(false, "Focus left Riot Client — password not pasted.");

        // Step 2: Paste password via Win+V-hidden clipboard -> Enter -> immediate wipe
        reportStatus($"Submitting Riot password for {accountLabel}...");
        if (!clipboard.CopySecretUtf8(passwordUtf8))
            return new SwitchResult(false, "Could not open clipboard for Riot password.");

        try
        {
            SendCtrlKey(VkA);
            await Task.Delay(60, ct);
            SendCtrlKey(VkV);
            await Task.Delay(140, ct);
            SendKey(VkReturn);
            await Task.Delay(320, ct);
        }
        finally
        {
            clipboard.ClearIfOwned();
        }

        return new SwitchResult(true, $"Submitted Riot login for {accountLabel} (clipboard wiped · complete 2FA/CAPTCHA if shown).");
    }

    internal static IntPtr FindRiotClientWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            string title = GetWindowTitle(hwnd);
            if (!string.Equals(title, "Riot Client", StringComparison.OrdinalIgnoreCase))
                return true;
            if (IsOwnedByRiotClient(hwnd))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    internal static bool IsRiotWindowReady(IntPtr hwnd)
    {
        return GetClientRect(hwnd, out Rect rect) && rect.Right >= 600 && rect.Bottom >= 450;
    }

    private static bool IsRiotForeground(IntPtr expectedHwnd)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (fg == expectedHwnd) return IsOwnedByRiotClient(fg);
        return string.Equals(GetWindowTitle(fg), "Riot Client", StringComparison.OrdinalIgnoreCase) &&
               IsOwnedByRiotClient(fg);
    }

    private static bool IsOwnedByRiotClient(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return string.Equals(proc.ProcessName, "Riot Client", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(proc.ProcessName, "RiotClientUx", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetWindowText(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    private static void ClickClientPoint(IntPtr hwnd, double xFraction, double yFraction)
    {
        if (!GetClientRect(hwnd, out Rect rect)) return;
        var pt = new PointStruct
        {
            X = (int)Math.Round(rect.Right * xFraction),
            Y = (int)Math.Round(rect.Bottom * yFraction)
        };
        if (!ClientToScreen(hwnd, ref pt)) return;

        bool hadOrig = GetCursorPos(out PointStruct orig);
        if (!SetCursorPos(pt.X, pt.Y)) return;
        Thread.Sleep(35);

        var inputs = new Input[]
        {
            MakeMouseInput(MouseEventLeftDown),
            MakeMouseInput(MouseEventLeftUp)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

        if (hadOrig)
        {
            Thread.Sleep(25);
            SetCursorPos(orig.X, orig.Y);
        }
    }

    private static void SendCtrlKey(ushort vk)
    {
        var inputs = new Input[]
        {
            MakeKeyInput(VkControl, keyUp: false),
            MakeKeyInput(vk, keyUp: false),
            MakeKeyInput(vk, keyUp: true),
            MakeKeyInput(VkControl, keyUp: true)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static void SendKey(ushort vk)
    {
        var inputs = new Input[]
        {
            MakeKeyInput(vk, keyUp: false),
            MakeKeyInput(vk, keyUp: true)
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static Input MakeKeyInput(ushort vk, bool keyUp) => new()
    {
        type = InputKeyboard,
        u = new InputUnion
        {
            ki = new KeybdInput { wVk = vk, dwFlags = keyUp ? KeyEventKeyUp : 0 }
        }
    };

    private static Input MakeMouseInput(uint flags) => new()
    {
        type = InputMouse,
        u = new InputUnion
        {
            mi = new MouseInput { dwFlags = flags }
        }
    };

    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const ushort VkTab = 0x09;
    private const ushort VkReturn = 0x0D;
    private const ushort VkControl = 0x11;
    private const ushort VkA = 0x41;
    private const ushort VkV = 0x56;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput mi;
        [FieldOffset(0)] public KeybdInput ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref PointStruct lpPoint);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointStruct lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);
}
