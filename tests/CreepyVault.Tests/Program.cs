using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CreepyVault;

internal static class TestRunner
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.WriteLine("CreepyVault Security, Crypto & Launcher Test Suite");
        Console.WriteLine("--------------------------------------------------");

        Run("Zero-network static source & csproj audit", TestZeroNetworkAudit);
        Run("Vault round-trip: Master Passphrase (AES-256-GCM + PBKDF2)", () => TestVaultRoundTrip(UnlockMode.MasterPassphrase, "CreepyWatch-Pass!99"));
        Run("Vault round-trip: Windows DPAPI (Zero-Password)", () => TestVaultRoundTrip(UnlockMode.WindowsDpapi, null));
        Run("Vault round-trip: Passphrase + Windows DPAPI (Double-Locked)", () => TestVaultRoundTrip(UnlockMode.PassphraseAndDpapi, "DoubleLock#2026"));
        Run("Vault rejects wrong passphrase", TestWrongPassphraseRejected);
        Run("Vault AAD rejects header mode tampering", TestHeaderTamperingRejected);
        Run("Vault GCM rejects ciphertext bit-flip", TestCiphertextTamperingRejected);
        Run("Vault re-keying across all unlock modes preserves accounts", TestModeMigrationAndRekey);
        Run("VaultSession.Dispose zeroes password & passphrase memory", TestMemoryWipeOnDispose);
        Run("Vault atomic save leaves no plaintext or .tmp file", TestNoPlaintextOnDisk);
        Run("Preflight game guard blocks Overwatch, Valorant, and LoL", TestPreflightGameGuard);
        Run("Battle.net SavedAccountNames prefill preserves config & disables AutoLogin", TestBattleNetConfigPrefill);
        Run("Battle.net UnifiedAuth login cache reset clears only common session state", TestBattleNetUnifiedAuthCacheReset);
        Run("Battle.net UnifiedAuth log parser detects all login stages", TestBattleNetAutoLoginLogParser);
        Run("RiotClientInstalls.json parser resolves custom drive install path", TestRiotInstallsParser);
        Run("SecureClipboard sets anti-history flags and sequence-checked wipe", TestSecureClipboard);

        Console.WriteLine("--------------------------------------------------");
        Console.WriteLine($"RESULT: {_passed}/{_passed + _failed} PASS");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name} -> {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static string MakeTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CreepyVaultTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TestZeroNetworkAudit()
    {
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string srcDir = Path.Combine(repoRoot, "src", "CreepyVault");
        Assert(Directory.Exists(srcDir), $"Source dir not found: {srcDir}");

        string[] forbidden =
        [
            "System.Net",
            "HttpClient",
            "WebClient",
            "WebRequest",
            "TcpClient",
            "UdpClient",
            "Socket",
            "WebView2",
            "PackageReference",
            "http://",
            "https://"
        ];

        var files = Directory.GetFiles(srcDir, "*.cs").Concat(Directory.GetFiles(srcDir, "*.csproj")).ToArray();
        Assert(files.Length >= 5, "Expected at least 5 source/project files to audit.");

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            foreach (string token in forbidden)
            {
                Assert(!text.Contains(token, StringComparison.OrdinalIgnoreCase),
                    $"Forbidden token '{token}' found in {Path.GetFileName(file)}");
            }
        }
    }

    private static void TestVaultRoundTrip(UnlockMode mode, string? passphrase)
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            byte[] passBytes = passphrase is null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(passphrase);

            using (var session = new VaultSession { Mode = mode })
            {
                if (passBytes.Length > 0) session.SetSessionPassphrase(passBytes);
                session.Settings.AutoLockMinutes = 5;
                session.Settings.ClipboardClearSeconds = 15;
                session.Settings.PrefillBattleNetEmail = true;

                var a1 = new AccountRecord
                {
                    Platform = AccountPlatform.BattleNet,
                    Label = "Main OW",
                    Handle = "ghostarun#1234",
                    Login = "main@creepywatch.local",
                    Notes = "Tank Main"
                };
                a1.SetPasswordChars("S3cret!OW#2026".AsSpan());

                var a2 = new AccountRecord
                {
                    Platform = AccountPlatform.Riot,
                    Label = "Valo Alt",
                    Handle = "ghost#CW",
                    Login = "ghost_alt_riot",
                    Notes = "Ascendant"
                };
                a2.SetPasswordChars("Riot$AltPass99".AsSpan());

                session.Accounts.Add(a1);
                session.Accounts.Add(a2);
                VaultStore.Save(path, session);
            }

            Assert(VaultStore.PeekUnlockMode(path) == mode, "PeekUnlockMode mismatch.");

            using var loaded = VaultStore.Load(path, passBytes);
            Assert(loaded.Mode == mode, "Loaded mode mismatch.");
            Assert(loaded.Settings.AutoLockMinutes == 5, "AutoLockMinutes mismatch.");
            Assert(loaded.Settings.ClipboardClearSeconds == 15, "ClipboardClearSeconds mismatch.");
            Assert(loaded.Accounts.Count == 2, "Account count mismatch.");
            Assert(loaded.Accounts[0].Label == "Main OW", "Account 0 label mismatch.");
            Assert(Encoding.UTF8.GetString(loaded.Accounts[0].PasswordUtf8) == "S3cret!OW#2026", "Account 0 password mismatch.");
            Assert(loaded.Accounts[1].Platform == AccountPlatform.Riot, "Account 1 platform mismatch.");
            Assert(Encoding.UTF8.GetString(loaded.Accounts[1].PasswordUtf8) == "Riot$AltPass99", "Account 1 password mismatch.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestWrongPassphraseRejected()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.PassphraseAndDpapi })
            {
                s.SetSessionPassphrase("Correct-Horse-99"u8);
                VaultStore.Save(path, s);
            }

            bool threw = false;
            try
            {
                using var _ = VaultStore.Load(path, "Wrong-Horse-99"u8);
            }
            catch (CryptographicException)
            {
                threw = true;
            }
            Assert(threw, "Expected CryptographicException for wrong passphrase.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestHeaderTamperingRejected()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.MasterPassphrase })
            {
                s.SetSessionPassphrase("Passphrase-AAD-Test"u8);
                VaultStore.Save(path, s);
            }

            byte[] bytes = File.ReadAllBytes(path);
            bytes[6] ^= 0x01; // Flip bit inside PBKDF2 iteration header field (covered by AAD)
            File.WriteAllBytes(path, bytes);

            bool threw = false;
            try
            {
                using var _ = VaultStore.Load(path, "Passphrase-AAD-Test"u8);
            }
            catch (CryptographicException)
            {
                threw = true;
            }
            Assert(threw, "Expected CryptographicException when header AAD is tampered.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestCiphertextTamperingRejected()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.WindowsDpapi })
            {
                VaultStore.Save(path, s);
            }

            byte[] bytes = File.ReadAllBytes(path);
            bytes[^1] ^= 0xFF;
            File.WriteAllBytes(path, bytes);

            bool threw = false;
            try
            {
                using var _ = VaultStore.Load(path, ReadOnlySpan<byte>.Empty);
            }
            catch (CryptographicException)
            {
                threw = true;
            }
            Assert(threw, "Expected CryptographicException on tampered ciphertext.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestModeMigrationAndRekey()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            using (var s = new VaultSession { Mode = UnlockMode.WindowsDpapi })
            {
                var acc = new AccountRecord { Label = "Alt1", Login = "alt@example.com" };
                acc.SetPasswordChars("InitialPass!".AsSpan());
                s.Accounts.Add(acc);
                VaultStore.Save(path, s);
            }

            // Migrate DPAPI -> PassphraseAndDpapi
            using (var loaded = VaultStore.Load(path, ReadOnlySpan<byte>.Empty))
            {
                loaded.Mode = UnlockMode.PassphraseAndDpapi;
                loaded.SetSessionPassphrase("NewDoublePass!22"u8);
                VaultStore.Save(path, loaded);
            }

            // Migrate PassphraseAndDpapi -> MasterPassphrase
            using (var loaded2 = VaultStore.Load(path, "NewDoublePass!22"u8))
            {
                Assert(loaded2.Accounts.Count == 1, "Account lost after first migration.");
                loaded2.Mode = UnlockMode.MasterPassphrase;
                loaded2.SetSessionPassphrase("PurePassOnly!33"u8);
                VaultStore.Save(path, loaded2);
            }

            using var finalSession = VaultStore.Load(path, "PurePassOnly!33"u8);
            Assert(finalSession.Mode == UnlockMode.MasterPassphrase, "Final mode mismatch.");
            Assert(Encoding.UTF8.GetString(finalSession.Accounts[0].PasswordUtf8) == "InitialPass!", "Password corrupted during rekey.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestMemoryWipeOnDispose()
    {
        var session = new VaultSession { Mode = UnlockMode.MasterPassphrase };
        session.SetSessionPassphrase("SuperSecretMaster!"u8);
        var acc = new AccountRecord { Label = "WipeCheck" };
        acc.SetPasswordChars("TopSecretPw#77".AsSpan());
        session.Accounts.Add(acc);

        Assert(acc.HasPassword, "Expected password before dispose.");
        session.Dispose();

        Assert(!acc.HasPassword, "Expected password cleared after dispose.");
        Assert(session.Accounts.Count == 0, "Expected accounts list cleared.");
        Assert(session.GetPassphraseUtf8().IsEmpty, "Expected session passphrase cleared.");
    }

    private static void TestNoPlaintextOnDisk()
    {
        string dir = MakeTempDir();
        try
        {
            string path = Path.Combine(dir, "vault.bin");
            const string uniqueSecret = "ULTRA_UNIQUE_PLAINTEXT_SENTINEL_991827";
            using (var s = new VaultSession { Mode = UnlockMode.MasterPassphrase })
            {
                s.SetSessionPassphrase("DiskCheckPass!1"u8);
                var acc = new AccountRecord { Label = "Sentinel", Login = "sentinel@test.local" };
                acc.SetPasswordChars(uniqueSecret.AsSpan());
                s.Accounts.Add(acc);
                VaultStore.Save(path, s);
            }

            Assert(!File.Exists(path + ".tmp"), "Leftover .tmp file found.");
            string rawAscii = Encoding.Latin1.GetString(File.ReadAllBytes(path));
            Assert(!rawAscii.Contains(uniqueSecret, StringComparison.Ordinal), "Plaintext password leaked to disk!");
            Assert(!rawAscii.Contains("sentinel@test.local", StringComparison.Ordinal), "Plaintext login leaked to disk!");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestPreflightGameGuard()
    {
        Assert(LauncherGuard.FindActiveGameProcess(() => ["explorer", "Discord"]) is null, "False positive when no game running.");
        Assert(LauncherGuard.FindActiveGameProcess(() => ["explorer", "Overwatch"]) == "Overwatch.exe", "Did not detect Overwatch.");
        Assert(LauncherGuard.FindActiveGameProcess(() => ["VALORANT-Win64-Shipping"]) == "VALORANT-Win64-Shipping.exe", "Did not detect Valorant.");
        Assert(LauncherGuard.FindActiveGameProcess(() => ["League of Legends"]) == "League of Legends.exe", "Did not detect League of Legends.");
    }

    private static void TestBattleNetConfigPrefill()
    {
        string dir = MakeTempDir();
        try
        {
            string cfgPath = Path.Combine(dir, "Battle.net.config");
            File.WriteAllText(cfgPath, """
            {
              "Client": {
                "AutoLogin": "true",
                "SavedAccountNames": "old1@test.com,alt@test.com,old2@test.com"
              },
              "Games": {
                "pro": { "CustomKey": 42 }
              }
            }
            """);

            bool ok = LauncherGuard.TryPrefillBattleNetConfig(cfgPath, "alt@test.com");
            Assert(ok, "TryPrefillBattleNetConfig returned false.");

            var root = JsonNode.Parse(File.ReadAllText(cfgPath))!.AsObject();
            Assert(root["Client"]!["SavedAccountNames"]!.GetValue<string>() == "alt@test.com,old1@test.com,old2@test.com",
                "SavedAccountNames order/dedup incorrect.");
            Assert(root["Client"]!["AutoLogin"]!.GetValue<string>() == "false", "AutoLogin not set to 'false'.");
            Assert(root["Games"]!["pro"]!["CustomKey"]!.GetValue<int>() == 42, "Unrelated config keys were not preserved.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestBattleNetUnifiedAuthCacheReset()
    {
        string dir = MakeTempDir();
        try
        {
            string common = Path.Combine(dir, "common");
            string otherAcct = Path.Combine(dir, "1191019817");
            Directory.CreateDirectory(Path.Combine(common, "Network"));
            Directory.CreateDirectory(Path.Combine(common, "Session Storage"));
            Directory.CreateDirectory(Path.Combine(common, "Local Storage", "leveldb"));
            Directory.CreateDirectory(Path.Combine(common, "GPUCache"));
            Directory.CreateDirectory(Path.Combine(otherAcct, "Network"));

            string cookies = Path.Combine(common, "Network", "Cookies");
            string journal = Path.Combine(common, "Network", "Cookies-journal");
            string sessionLog = Path.Combine(common, "Session Storage", "000004.log");
            string localLog = Path.Combine(common, "Local Storage", "leveldb", "000003.log");
            string gpuData = Path.Combine(common, "GPUCache", "data_0");
            string otherCookies = Path.Combine(otherAcct, "Network", "Cookies");

            File.WriteAllText(cookies, "old-cookie");
            File.WriteAllText(journal, "old-journal");
            File.WriteAllText(sessionLog, "old-session");
            File.WriteAllText(localLog, "old-local");
            File.WriteAllText(gpuData, "keep-gpu");
            File.WriteAllText(otherCookies, "keep-other-account");

            bool cleared = LauncherGuard.TryResetBattleNetLoginCache(common);
            Assert(cleared, "Expected TryResetBattleNetLoginCache to report cleared.");
            Assert(!File.Exists(cookies), "common Cookies was not deleted.");
            Assert(!File.Exists(journal), "common Cookies-journal was not deleted.");
            Assert(!Directory.Exists(Path.Combine(common, "Session Storage")), "common Session Storage was not deleted.");
            Assert(!Directory.Exists(Path.Combine(common, "Local Storage")), "common Local Storage was not deleted.");
            Assert(File.Exists(gpuData), "GPUCache should be preserved.");
            Assert(File.Exists(otherCookies), "Per-account numeric cache should be preserved.");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestBattleNetAutoLoginLogParser()
    {
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=Login")
            == BattleNetAuthStage.EmailReady, "Expected EmailReady.");
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=LoginCredential")
            == BattleNetAuthStage.PasswordReady, "Expected PasswordReady.");
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: finished loading. statusCode=200 state=Authenticator")
            == BattleNetAuthStage.Authenticator, "Expected Authenticator.");
        Assert(BattleNetAutoLogin.ParseLogChunk("E [UnifiedAuth] UAuth: login error: errorCode=INVALID_PASSWORD")
            == BattleNetAuthStage.InvalidPassword, "Expected InvalidPassword.");
        Assert(BattleNetAutoLogin.ParseLogChunk("D [UnifiedAuth] UAuth: web login complete, beginning connection.")
            == BattleNetAuthStage.Completed, "Expected Completed.");
    }

    private static void TestRiotInstallsParser()
    {
        string dir = MakeTempDir();
        try
        {
            string jsonPath = Path.Combine(dir, "RiotClientInstalls.json");
            File.WriteAllText(jsonPath, """
            {
              "rc_default": "D:/Riot Games/Riot Client/RiotClientServices.exe",
              "rc_live": "D:/Riot Games/Riot Client/RiotClientServices.exe"
            }
            """);

            string? resolved = LauncherGuard.ParseRiotClientInstallPath(jsonPath);
            Assert(resolved == @"D:\Riot Games\Riot Client\RiotClientServices.exe", $"Unexpected Riot path: {resolved}");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void TestSecureClipboard()
    {
        var clip = new SecureClipboard();
        bool copied = clip.CopySecretText("CreepyVault_ClipTest_42");
        Assert(copied, "Failed to copy secret to Windows clipboard.");
        Assert(clip.HasActiveSecret, "Expected HasActiveSecret = true after copy.");
        Assert(Clipboard.GetText() == "CreepyVault_ClipTest_42", "Clipboard text mismatch.");

        // Verify anti-history clipboard formats are present
        uint fmtHist = RegisterClipboardFormat("CanIncludeInClipboardHistory");
        uint fmtCloud = RegisterClipboardFormat("CanUploadToCloudClipboard");
        uint fmtExcl = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        Assert(IsClipboardFormatAvailable(fmtHist), "CanIncludeInClipboardHistory format missing.");
        Assert(IsClipboardFormatAvailable(fmtCloud), "CanUploadToCloudClipboard format missing.");
        Assert(IsClipboardFormatAvailable(fmtExcl), "ExcludeClipboardContentFromMonitorProcessing format missing.");

        // Verify owned wipe clears it
        bool wiped = clip.ClearIfOwned();
        Assert(wiped, "Expected ClearIfOwned to clear our secret.");
        Assert(string.IsNullOrEmpty(Clipboard.GetText()), "Clipboard should be empty after ClearIfOwned.");

        // Verify ClearIfOwned does NOT clobber user's subsequent copy
        Assert(clip.CopySecretText("TempSecret"), "Second copy failed.");
        Clipboard.SetText("UserCopiedSomethingElse");
        Assert(!clip.HasActiveSecret, "Expected HasActiveSecret = false after external clipboard write.");
        Assert(!clip.ClearIfOwned(), "ClearIfOwned should return false when clipboard changed externally.");
        Assert(Clipboard.GetText() == "UserCopiedSomethingElse", "External clipboard content was clobbered!");
        Clipboard.Clear();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);
}
