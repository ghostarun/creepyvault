using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CreepyVault;

internal enum BattleNetAuthStage
{
    None,
    EmailReady,
    PasswordReady,
    Authenticator,
    InvalidPassword,
    Completed
}

internal static class BattleNetAutoLogin
{
    public static async Task<SwitchResult> CompleteLoginAsync(
        string accountLabel,
        string loginEmail,
        byte[] passwordUtf8Owned,
        SecureClipboard clipboard,
        DateTime launchedUtc,
        Action<string> reportStatus,
        CancellationToken ct)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(loginEmail) || passwordUtf8Owned.Length == 0)
                return new SwitchResult(false, "Account needs both login and password saved for auto-login.");

            return await CompleteLoginCoreAsync(accountLabel, loginEmail, passwordUtf8Owned, clipboard, launchedUtc, reportStatus, ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordUtf8Owned);
        }
    }

    private static async Task<SwitchResult> CompleteLoginCoreAsync(
        string accountLabel,
        string loginEmail,
        byte[] passwordUtf8,
        SecureClipboard clipboard,
        DateTime launchedUtc,
        Action<string> reportStatus,
        CancellationToken ct)
    {
        string logsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Battle.net",
            "Logs");

        string? logPath = null;
        long logOffset = 0;

        reportStatus("Waiting for Battle.net Login screen...");

        // Step 1: Wait for Battle.net Login window + fresh log showing Email screen ready
        var step1Deadline = DateTime.UtcNow.AddSeconds(18);
        IntPtr loginHwnd = IntPtr.Zero;
        BattleNetAuthStage stage = BattleNetAuthStage.None;

        while (DateTime.UtcNow < step1Deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (LauncherGuard.FindActiveGameProcess() is { } game)
                return new SwitchResult(false, $"Aborted: {game} started.");

            if (logPath is null)
                logPath = FindNewestBattleNetLog(logsDir, launchedUtc.AddSeconds(-3));

            if (logPath is not null)
            {
                stage = ScanLogForStage(logPath, ref logOffset);
                if (stage == BattleNetAuthStage.EmailReady || stage == BattleNetAuthStage.PasswordReady)
                {
                    loginHwnd = FindBattleNetLoginWindow();
                    if (loginHwnd != IntPtr.Zero) break;
                }
            }
            await Task.Delay(180, ct);
        }

        if (loginHwnd == IntPtr.Zero)
            return new SwitchResult(false, "Timed out waiting for Battle.net Login window.");

        // Allow Chromium post-load resize & layout to settle (~380ms in Battle.net logs)
        await Task.Delay(550, ct);

        // Step 2: If on Email screen, focus Email box, paste verified Login, and press Enter (Continue)
        if (stage == BattleNetAuthStage.EmailReady)
        {
            reportStatus($"Submitting Battle.net email for {accountLabel}...");
            if (!EnsureBattleNetForeground(loginHwnd))
                return new SwitchResult(false, "Battle.net Login window was not focused — aborted auto-submit.");

            if (!clipboard.CopySecretText(loginEmail))
                return new SwitchResult(false, "Could not open clipboard for login email.");

            try
            {
                // Click center of Email input (~50% W, 35.5% H), Ctrl+A, Ctrl+V, Enter
                ClickClientFraction(loginHwnd, 0.50, 0.355);
                await Task.Delay(120, ct);
                if (!IsBattleNetLoginForeground(loginHwnd))
                    return new SwitchResult(false, "Focus left Battle.net Login — aborted.");

                SendCtrlKey(VkA);
                await Task.Delay(60, ct);
                SendCtrlKey(VkV);
                await Task.Delay(120, ct);
                SendKey(VkReturn);
            }
            finally
            {
                await Task.Delay(200, ct);
                clipboard.ClearIfOwned();
            }

            // Wait for Password screen; if Enter didn't trigger Continue after 1.8s, click the Continue button once
            reportStatus("Waiting for Battle.net password screen...");
            var step2Deadline = DateTime.UtcNow.AddSeconds(12);
            bool clickedContinueFallback = false;
            var fallbackAt = DateTime.UtcNow.AddSeconds(1.8);

            while (DateTime.UtcNow < step2Deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (LauncherGuard.FindActiveGameProcess() is { } game)
                    return new SwitchResult(false, $"Aborted: {game} started.");

                stage = ScanLogForStage(logPath!, ref logOffset);
                if (stage == BattleNetAuthStage.PasswordReady) break;
                if (stage == BattleNetAuthStage.Authenticator)
                    return new SwitchResult(true, "Battle.net Authenticator prompt open — approve on phone.");

                if (!clickedContinueFallback && DateTime.UtcNow >= fallbackAt)
                {
                    clickedContinueFallback = true;
                    loginHwnd = FindBattleNetLoginWindow();
                    if (loginHwnd != IntPtr.Zero && EnsureBattleNetForeground(loginHwnd))
                    {
                        ClickClientFraction(loginHwnd, 0.50, 0.51); // Continue button center
                    }
                }
                await Task.Delay(150, ct);
            }
        }

        if (stage != BattleNetAuthStage.PasswordReady)
            return new SwitchResult(false, "Battle.net password screen did not appear in time (paste manually with Copy Pass).");

        // Wait for Password box auto-focus & layout settle
        await Task.Delay(550, ct);
        loginHwnd = FindBattleNetLoginWindow();
        if (loginHwnd == IntPtr.Zero || !EnsureBattleNetForeground(loginHwnd))
            return new SwitchResult(false, "Battle.net Login window not focused — paste password manually.");

        if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
            return new SwitchResult(false, $"Aborted: {activeGame} started.");

        // Step 3: Copy password to Win+V-hidden clipboard -> Ctrl+V -> Enter -> immediate wipe
        reportStatus($"Signing in to {accountLabel}...");
        if (!clipboard.CopySecretUtf8(passwordUtf8))
            return new SwitchResult(false, "Could not open clipboard for password.");

        try
        {
            if (!IsBattleNetLoginForeground(loginHwnd))
                return new SwitchResult(false, "Focus left Battle.net Login — password not pasted.");

            // Click center of Password box (~50% W, 38.5% H) to ensure focus, Ctrl+A, Ctrl+V, Enter
            ClickClientFraction(loginHwnd, 0.50, 0.385);
            await Task.Delay(100, ct);
            if (!IsBattleNetLoginForeground(loginHwnd))
                return new SwitchResult(false, "Focus left Battle.net Login — password not pasted.");

            SendCtrlKey(VkA);
            await Task.Delay(50, ct);
            SendCtrlKey(VkV);
            await Task.Delay(120, ct);
            SendKey(VkReturn);
            await Task.Delay(320, ct);
        }
        finally
        {
            clipboard.ClearIfOwned();
        }

        // Step 4: Brief confirmation watch for Authenticator / Invalid Password / Login Complete
        var confirmDeadline = DateTime.UtcNow.AddSeconds(7);
        while (DateTime.UtcNow < confirmDeadline)
        {
            ct.ThrowIfCancellationRequested();
            var outcome = ScanLogForStage(logPath!, ref logOffset);
            if (outcome == BattleNetAuthStage.Authenticator)
                return new SwitchResult(true, $"Password submitted for {accountLabel} · approve Authenticator on phone.");
            if (outcome == BattleNetAuthStage.InvalidPassword)
                return new SwitchResult(false, $"Battle.net rejected password for {accountLabel} — check saved credentials.");
            if (outcome == BattleNetAuthStage.Completed)
                return new SwitchResult(true, $"Signed in to Battle.net as {accountLabel} (clipboard wiped).");
            await Task.Delay(200, ct);
        }

        return new SwitchResult(true, $"Submitted Battle.net login for {accountLabel} (clipboard wiped).");
    }

    internal static BattleNetAuthStage ParseLogChunk(string chunk)
    {
        BattleNetAuthStage latest = BattleNetAuthStage.None;
        foreach (string line in chunk.Split('\n'))
        {
            if (line.Contains("web login complete", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("browser state changed: Done", StringComparison.OrdinalIgnoreCase))
            {
                latest = BattleNetAuthStage.Completed;
            }
            else if (line.Contains("INVALID_PASSWORD", StringComparison.OrdinalIgnoreCase))
            {
                latest = BattleNetAuthStage.InvalidPassword;
            }
            else if (line.Contains("finished loading. statusCode=200 state=Authenticator", StringComparison.OrdinalIgnoreCase))
            {
                latest = BattleNetAuthStage.Authenticator;
            }
            else if (line.Contains("finished loading. statusCode=200 state=LoginCredential", StringComparison.OrdinalIgnoreCase))
            {
                latest = BattleNetAuthStage.PasswordReady;
            }
            else if (line.Contains("finished loading. statusCode=200 state=Login", StringComparison.OrdinalIgnoreCase))
            {
                latest = BattleNetAuthStage.EmailReady;
            }
        }
        return latest;
    }

    private static string? FindNewestBattleNetLog(string logsDir, DateTime minCreatedUtc)
    {
        if (!Directory.Exists(logsDir)) return null;
        try
        {
            return Directory.GetFiles(logsDir, "battle.net-*.log")
                .Select(p => new FileInfo(p))
                .Where(fi => fi.LastWriteTimeUtc >= minCreatedUtc)
                .OrderByDescending(fi => fi.CreationTimeUtc)
                .ThenByDescending(fi => fi.LastWriteTimeUtc)
                .Select(fi => fi.FullName)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static BattleNetAuthStage ScanLogForStage(string logPath, ref long offset)
    {
        try
        {
            using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length <= offset) return BattleNetAuthStage.None;
            fs.Seek(offset, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, leaveOpen: true);
            string chunk = reader.ReadToEnd();
            offset = fs.Position;
            return ParseLogChunk(chunk);
        }
        catch
        {
            return BattleNetAuthStage.None;
        }
    }

    private static IntPtr FindBattleNetLoginWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            string title = GetWindowTitle(hwnd);
            if (!string.Equals(title, "Battle.net Login", StringComparison.OrdinalIgnoreCase))
                return true;
            if (IsOwnedByBattleNet(hwnd))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static bool EnsureBattleNetForeground(IntPtr hwnd)
    {
        if (IsBattleNetLoginForeground(hwnd)) return true;
        ShowWindow(hwnd, SwRestore);
        SetForegroundWindow(hwnd);
        Thread.Sleep(120);
        return IsBattleNetLoginForeground(hwnd);
    }

    private static bool IsBattleNetLoginForeground(IntPtr expectedHwnd)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (fg == expectedHwnd) return IsOwnedByBattleNet(fg);
        return string.Equals(GetWindowTitle(fg), "Battle.net Login", StringComparison.OrdinalIgnoreCase) &&
               IsOwnedByBattleNet(fg);
    }

    private static bool IsOwnedByBattleNet(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return false;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return string.Equals(proc.ProcessName, "Battle.net", StringComparison.OrdinalIgnoreCase);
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

    private static void ClickClientFraction(IntPtr hwnd, double xFraction, double yFraction)
    {
        if (!GetClientRect(hwnd, out Rect rect)) return;
        var pt = new PointStruct
        {
            X = (int)Math.Round(rect.Right * xFraction),
            Y = (int)Math.Round(rect.Bottom * yFraction)
        };
        if (!ClientToScreen(hwnd, ref pt)) return;

        int vLeft = GetSystemMetrics(SmXVirtualScreen);
        int vTop = GetSystemMetrics(SmYVirtualScreen);
        int vWidth = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen));
        int vHeight = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen));

        int absX = (int)Math.Round((pt.X - vLeft) * 65535.0 / (vWidth - 1));
        int absY = (int)Math.Round((pt.Y - vTop) * 65535.0 / (vHeight - 1));

        var inputs = new Input[3];
        inputs[0] = MakeMouseInput(absX, absY, MouseEventMove | MouseEventAbsolute | MouseEventVirtualDesk);
        inputs[1] = MakeMouseInput(absX, absY, MouseEventLeftDown | MouseEventAbsolute | MouseEventVirtualDesk);
        inputs[2] = MakeMouseInput(absX, absY, MouseEventLeftUp | MouseEventAbsolute | MouseEventVirtualDesk);
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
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

    private static Input MakeMouseInput(int dx, int dy, uint flags) => new()
    {
        type = InputMouse,
        u = new InputUnion
        {
            mi = new MouseInput { dx = dx, dy = dy, dwFlags = flags }
        }
    };

    private const int SwRestore = 9;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint KeyEventKeyUp = 0x0002;
    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventVirtualDesk = 0x4000;
    private const uint MouseEventAbsolute = 0x8000;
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
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref PointStruct lpPoint);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);
}
