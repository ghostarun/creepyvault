using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;

namespace CreepyVault;

internal static class RiotUiaLogin
{
    public static SwitchResult FillForegroundRiotSignIn(
        string accountLabel,
        string username,
        byte[] passwordUtf8Owned)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(username) || passwordUtf8Owned.Length == 0)
                return new SwitchResult(false, "Account needs both username and password saved for Riot UIA fill.");

            if (LauncherGuard.FindActiveGameProcess() is { } activeGame)
                return new SwitchResult(false, $"Blocked: {activeGame} is running.");

            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || !IsRiotClientWindow(fg))
                return new SwitchResult(false, "Focus the Riot Client Sign In window first, then press Ctrl+Alt+R.");

            if (!TryLocateSignInFields(fg, out var userVal, out var passVal, out string reason))
                return new SwitchResult(false, reason);

            // Step 1: Write username directly via UIA ValuePattern (zero clipboard, zero SendInput)
            userVal.SetValue(username);

            // Step 2: Re-verify game guard, foreground window, and password element before writing password
            if (LauncherGuard.FindActiveGameProcess() is { } activeGame2)
                return new SwitchResult(false, $"Aborted before password: {activeGame2} started.");

            if (GetForegroundWindow() != fg || !IsRiotClientWindow(fg))
                return new SwitchResult(false, "Focus left Riot Client — password not entered.");

            if (!TryLocateSignInFields(fg, out _, out var passVal2, out string reason2))
                return new SwitchResult(false, $"Form changed before password: {reason2}");

            string pw = Encoding.UTF8.GetString(passwordUtf8Owned);
            passVal2.SetValue(pw);

            return new SwitchResult(true, $"Filled Riot Sign In for {accountLabel} via UIA (zero clipboard) — click Sign In.");
        }
        catch (ElementNotAvailableException)
        {
            return new SwitchResult(false, "Riot Sign In form closed or changed during fill.");
        }
        catch (Exception ex)
        {
            return new SwitchResult(false, $"Riot UIA fill failed: {ex.Message}");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordUtf8Owned);
        }
    }

    private static bool TryLocateSignInFields(
        IntPtr hwnd,
        out ValuePattern usernamePattern,
        out ValuePattern passwordPattern,
        out string errorReason)
    {
        usernamePattern = null!;
        passwordPattern = null!;
        errorReason = string.Empty;

        AutomationElement root = AutomationElement.FromHandle(hwnd);
        var editCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
        AutomationElementCollection edits = root.FindAll(TreeScope.Descendants, editCond);

        AutomationElement? userEl = null;
        AutomationElement? passEl = null;

        foreach (AutomationElement el in edits)
        {
            var cur = el.Current;
            if (!cur.IsEnabled || cur.IsOffscreen) continue;

            if (string.Equals(cur.AutomationId, "username", StringComparison.OrdinalIgnoreCase) && !cur.IsPassword)
            {
                if (userEl is not null)
                {
                    errorReason = "Multiple username fields detected — refusing to fill.";
                    return false;
                }
                userEl = el;
            }
            else if (string.Equals(cur.AutomationId, "password", StringComparison.OrdinalIgnoreCase) && cur.IsPassword)
            {
                if (passEl is not null)
                {
                    errorReason = "Multiple password fields detected — refusing to fill.";
                    return false;
                }
                passEl = el;
            }
        }

        if (userEl is null || passEl is null)
        {
            errorReason = "Riot Sign In screen not detected (if already signed in, click Sign Out first).";
            return false;
        }

        if (!userEl.TryGetCurrentPattern(ValuePattern.Pattern, out object? uObj) || uObj is not ValuePattern uPat || uPat.Current.IsReadOnly)
        {
            errorReason = "Riot username field is not writable via UIA.";
            return false;
        }

        if (!passEl.TryGetCurrentPattern(ValuePattern.Pattern, out object? pObj) || pObj is not ValuePattern pPat || pPat.Current.IsReadOnly)
        {
            errorReason = "Riot password field is not writable via UIA.";
            return false;
        }

        usernamePattern = uPat;
        passwordPattern = pPat;
        return true;
    }

    private static bool IsRiotClientWindow(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetWindowText(hwnd, sb, sb.Capacity);
        string title = len > 0 ? sb.ToString(0, len) : string.Empty;
        if (!string.Equals(title, "Riot Client", StringComparison.OrdinalIgnoreCase))
            return false;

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

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
