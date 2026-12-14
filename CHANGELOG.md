# Changelog — CreepyVault

All notable changes to **CreepyVault** (`src/CreepyVault/`, `tests/CreepyVault.Tests/`, and `scripts/build-release.ps1`) are documented in this file.

This project follows [Semantic Versioning](https://semver.org/) (`MAJOR.MINOR.PATCH`) and [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). Detailed per-release engineering patch logs live under [`docs/patches/`](./docs/patches/README.md).

---

## [Unreleased]

- Optional encrypted vault backup export/import dialog.

---

## [1.0.0] — 2026-12-14

**Patch log:** [`docs/patches/v1.0.0-initial-release.md`](./docs/patches/v1.0.0-initial-release.md) · **Git tag:** `v1.0.0`

### Added
- **100% Offline Zero-Dependency Architecture (`src/CreepyVault/`):** Pure C# `.NET 11` WinForms with `0` NuGet packages and zero network/HTTP/socket/WebView2 references.
- **Encrypted Local Vault (`Vault.cs`):** AES-256-GCM with per-save random 96-bit nonce, full header AAD authentication, atomic temp-file writes, and three selectable unlock modes: **Passphrase + Windows DPAPI**, **Master Passphrase Only** (PBKDF2-HMAC-SHA256, 600k iterations), and **Windows DPAPI Only** (`crypt32.dll` `CryptProtectData`). Explicit `CryptographicOperations.ZeroMemory` wiping on lock/dispose + configurable idle auto-lock.
- **Anti-Cheat Safe Launcher Guard (`LauncherGuard.cs`):** Hard-blocks switching while `Overwatch.exe`, `VALORANT-Win64-Shipping.exe`, `VALORANT.exe`, or `League of Legends.exe` is running; clean Battle.net & Riot Client discovery (including `RiotClientInstalls.json`), graceful close & relaunch, and opt-in Battle.net `SavedAccountNames` email prefill (`AutoLogin = "false"`).
- **Auto-Wiping Safe Clipboard (`SecureClipboard.cs`):** Win32 clipboard isolation (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`, `CanUploadToCloudClipboard = 0`) + sequence-checked 12s auto-wipe.
- **Matte Dark Native UI (`MainForm.cs`, `Dialogs.cs`):** Windows 11 DWM dark titlebar, Setup / Unlock / Vault views, owner-drawn flat account list, inline Settings & live mode re-keying, and keyboard shortcuts (`Ctrl+N`, `Ctrl+L`, `Esc`).
- **Offline Test Suite & Release Builder (`tests/CreepyVault.Tests/`, `scripts/build-release.ps1`):** 14 automated tests (including zero-network static audit) + portable `140.7 KB` single-file `CreepyVault.exe` + `SHA256SUMS.txt`.

### Verification
- `.\scripts\build-release.ps1 -Version 1.0.0`: **`14/14` PASS**, `0` network references, `release/CreepyVault.exe` (`140.7 KB`), portable ZIP (`67.1 KB`), `release/SHA256SUMS.txt` generated, and live launch/exit smoke test PASS (`exit 0`, zero leftover files).
