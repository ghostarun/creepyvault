# CreepyVault

**100% offline, zero-network, auditable personal alt-account vault & safe launcher switcher** for Battle.net (Overwatch) and Riot Client (Valorant / League of Legends) on Windows 11 — built for the **CreepyWatch** stack.

---

## Security & Anti-Cheat Guarantees

1. **Physically Zero-Network (Zero Dependencies):**
   - Pure C# `.NET 11` WinForms (`0` NuGet packages).
   - Zero references to `System.Net`, `HttpClient`, `WebClient`, sockets, HTTP servers, Node, or WebView2.
   - Verify yourself in 5 seconds (PowerShell 5.1):
     ```powershell
     Select-String -Path .\src\CreepyVault\*.cs, .\src\CreepyVault\*.csproj -Pattern 'System\.Net|HttpClient|WebClient|WebRequest|TcpClient|UdpClient|Socket|WebView2|PackageReference|https?://'
     ```
     *(Returns zero matches.)*

2. **Encryption at Rest & Memory Hygiene (`src/CreepyVault/Vault.cs`):**
   - Local encrypted binary vault at `%LOCALAPPDATA%\CreepyVault\vault.bin` using atomic temp-file writes (`vault.bin.tmp` -> replace). Zero plaintext on disk.
   - **AES-256-GCM** with fresh random 96-bit nonce per save and full header **AAD** authentication (prevents mode/KDF downgrade tampering).
   - **Three selectable unlock modes** (switchable anytime in Settings):
     - **Passphrase + Windows DPAPI** *(Double-Locked)*: `PBKDF2-HMAC-SHA256` (600,000 iterations) + `CryptProtectData` (`CurrentUser`) combined via `HKDF-SHA256`.
     - **Master Passphrase Only**: `PBKDF2-HMAC-SHA256` (600,000 iterations) -> AES-256-GCM.
     - **Windows DPAPI Only** *(Zero-Password)*: Instant unlock bound to your Windows user account via `crypt32.dll` `CryptProtectData`.
   - Passwords stay in `byte[]` buffers wiped via `CryptographicOperations.ZeroMemory` on lock/exit, plus configurable idle auto-lock (default `2 min`) and optional lock-on-minimize.

3. **100% Anti-Cheat & Launcher Safe (`src/CreepyVault/LauncherGuard.cs`):**
   - Zero memory injection, zero DLL hooks, zero anti-cheat interaction (`vgc`/`vgk` are never touched), zero game-file or Riot token tampering.
   - **Preflight Game Guard:** Hard-blocks switching whenever `Overwatch.exe`, `VALORANT-Win64-Shipping.exe`, `VALORANT.exe`, or `League of Legends.exe` is running.
   - **Clean Launcher Cycle & 1-Click Battle.net Auto-Login:** Gracefully closes only the idle launcher (`Battle.net.exe` or `RiotClientServices.exe`), resets Battle.net's UnifiedAuth login cookie jar (`%LOCALAPPDATA%\Battle.net\BrowserCaches\common\Network\Cookies` + `Session Storage` / `Local Storage`), and relaunches cleanly. For Battle.net (toggleable in Settings), CreepyVault watches Battle.net's own local log for `state=Login` → `state=LoginCredential`, verifies the foreground window is `"Battle.net Login"` (`Battle.net.exe`), pastes email → Continue → pastes password via the Win+V-hidden clipboard → submits → wipes clipboard immediately (`Cancel` / `Esc` anytime; pauses cleanly on Authenticator 2FA). Riot Client uses safe clipboard-only flow (never sends synthetic input near Vanguard).
   - **Zero Background Polling:** No background `Process.GetProcesses()` timers — `0.00%` CPU while gaming.

4. **Auto-Wiping Safe Clipboard (`src/CreepyVault/SecureClipboard.cs`):**
   - Sets Win32 `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`, and `CanUploadToCloudClipboard = 0` so secrets never appear in `Win+V` Clipboard History or Windows Cloud Sync.
   - Sequence-checked auto-wipe clears the clipboard after `12s` (configurable `5–60s`), on `Esc` / `Clear Now`, or on lock/exit — without overwriting anything else you copied afterwards.

5. **Personal Scope:** Built strictly for managing your **own** personal alt accounts locally.

---

## 5-Minute Friend Audit & Hash Verification

Every file in `src/CreepyVault/` is short and direct:
- `src/CreepyVault/Vault.cs` — AES-256-GCM, PBKDF2-HMAC-SHA256, Win32 DPAPI, memory wiping
- `src/CreepyVault/LauncherGuard.cs` — Active-game preflight guard, launcher discovery & clean relaunch
- `src/CreepyVault/SecureClipboard.cs` — Win32 clipboard isolation & sequence-checked auto-wipe
- `src/CreepyVault/MainForm.cs` & `Dialogs.cs` — Matte dark native Windows UI
- `src/CreepyVault/Program.cs` — Single-instance entry point

Verify a downloaded release binary against `release/SHA256SUMS.txt`:
```powershell
Get-FileHash .\release\CreepyVault.exe -Algorithm SHA256
Get-Content .\release\SHA256SUMS.txt
```

---

## Build & Run (PowerShell 5.1)

Requires `.NET 11` Desktop Runtime (`win-x64`) to run the `< 1 MB` portable binary, or `.NET 11` SDK to build from source.

```powershell
# Run security, crypto, and launcher tests (works 100% offline)
dotnet run --project .\tests\CreepyVault.Tests\CreepyVault.Tests.csproj -c Release

# Build portable single-file release\CreepyVault.exe + SHA256SUMS.txt
.\scripts\build-release.ps1
```

## Shortcuts
- `Ctrl + 1` — Copy selected account Login (auto-wiping clipboard)
- `Ctrl + 2` — Copy selected account Password (auto-wiping clipboard)
- `Ctrl + N` — Add account
- `Ctrl + L` — Lock vault immediately (wipes memory + clipboard)
- `Esc` — Clear active secret from clipboard immediately
