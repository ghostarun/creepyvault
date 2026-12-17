# CreepyVault v1.1.1 — 2-Family Critic Council Synthesis (Flaw Union)

**Date:** 2026-12-17 04:33 IST  
**Panel:** `Claude Opus 5.5 max` (`3.0/10`) + `GPT-6.3 Astra high` (`3.0/10`)  
**Reports:** [CRITIC-REVIEW-OPUS.md](./CRITIC-REVIEW-OPUS.md) · [CRITIC-REVIEW-ASTRA.md](./CRITIC-REVIEW-ASTRA.md)  
**Synthesis Rule:** **Flaw Union, Not Majority Vote** — corroborated findings marked `[2/2]`, unique verified catches preserved at full severity `[1/2]`.

---

## Executive Verdict: **3.0 / 10 — HOLD FRIEND DISTRIBUTION**

Both independent critics scored **CreepyVault `v1.1.1`** at **`3.0 / 10`** against the *"hand to CreepyWatch friends in Discord without supervision"* bar. While the **core vault cryptography** (AES-256-GCM + AAD + PBKDF2-600k + HKDF + DPAPI + atomic writes) and **zero-network purity** hold up solidly, both critics independently flagged **P0/P1 blockers** in auto-login safety, clipboard/session lifecycle, antivirus/SmartScreen friction, `.NET 11` runtime friction, and release provenance.

*(Note: `v1.2.0` (`afe9748`) already landed during synthesis — it added opt-in Riot Auto-Login (default OFF) and fixed Astra's P0 #1 clipboard-fallthrough and P0 #3 `ClearIfOwned()` state loss, while the remaining corroborated P0/P1s below still require a dedicated hardening pass before sharing with friends.)*

---

## Corroborated & Unique P0 / P1 Flaw Union Ledger

| Sev | Consensus | Flaw | Status in `v1.2.0` |
|:---:|:---:|---|---|
| **P0** | `[2/2]` | **Battle.net auto-login can paste a password into the wrong app or wrong account:** Checks focus once, then sends `Ctrl+A` / `Ctrl+V` / `Enter` over ~200ms without re-checking or blocking input (an Alt+Tab to Discord pastes & sends the password there). Also accepts any password-first screen without verifying which account is shown; enabled by default. | **OPEN** |
| **P0** | `[1/2 Astra]` | **Failed Login clipboard copy silently fell through to copying Password** (`MainForm.cs:664–675`). | **FIXED in `v1.2.0`** |
| **P0** | `[1/2 Astra]` | **Clipboard `ClearIfOwned()` forgot tracking even when `EmptyClipboard()` failed** (`SecureClipboard.cs:79–99`). | **FIXED in `v1.2.0`** |
| **P1** | `[2/2]` | **Idle auto-lock (default 2m) fires while a modal dialog (`Add`/`Edit`/`Settings`/`Delete`) is open**, leaving the dialog open against a disposed session (`NullReferenceException` or silent lost edit). | **OPEN** |
| **P1** | `[2/2]` | **Plaintext alt emails accumulate in `%APPDATA%\Battle.net\Battle.net.config` (`SavedAccountNames`) by default**, contradicting "zero plaintext on disk" and "opt-in" claims; never cleaned up on vault delete. | **OPEN** |
| **P1** | `[2/2]` | **Release provenance mismatch:** `CreepyVault.exe` was built before `git commit`, so PE `ProductVersion` embeds the previous tag's commit SHA (`v1.1.0` inside `v1.1.1`), ZIP lacks source & `SHA256SUMS.txt`, and `build-release.ps1` defaults `-Version` to `1.0.0`. | **OPEN** |
| **P1** | `[2/2]` | **Unsigned binary + infostealer-like API profile:** Calling `CryptProtectData` + deleting Chromium `Cookies` + `SendInput` + `OpenClipboard` + killing processes in an unsigned `.exe` will trigger Windows SmartScreen / Smart App Control / Defender heuristics on friends' PCs. | **OPEN** |
| **P1** | `[2/2]` | **Wrong password / uncertain login state reported as `Ok=true`:** `ParseLogChunk` keeps only the last line per poll; Battle.net logs `INVALID_PASSWORD` followed 25ms later by `state=LoginCredential` reloading, so rejected passwords often report success; 8s timeout also returns `Ok=true`. | **OPEN** |
| **P1** | `[2/2]` | **DPI / Scaling fragility:** Click coordinates calibrated at 100% scaling (`388×664`); `MinExpandedLoginHeight = 500` physical px is only `333` logical px at 150% scaling. | **OPEN** |
| **P1** | `[1/2 Opus]` | **Unnecessary `.NET 11` requirement:** Compiles cleanly on `.NET 10 LTS` (`0` errors, `0` warnings) — or ship a self-contained build for friends without `.NET` Desktop Runtime. | **OPEN** |
| **P1** | `[1/2 Astra]` | **Failed vault save / re-key leaves in-memory UI ahead of disk** (mutates/disposes old password/passphrase before `VaultStore.Save` succeeds). | **OPEN** |
| **P1** | `[1/2 Astra]` | **Lock / Cancel cannot abort an in-flight `LauncherGuard.SafeSwitch`**, and `Esc` is form-local while the launcher holds focus. | **OPEN** |
| **P1** | `[2/2]` | **Honesty / Anti-cheat & Memory-Wipe overclaims:** README/CHANGELOG overstate "100% anti-cheat safe" (unverifiable vendor claim, especially now with opt-in Riot `SendInput`), "zero CPU" (500ms timer), and "memory wiped on lock" (Opus measured 9 Base64 + 6 UTF-16 password copies remaining in full process memory dumps after lock due to WinForms/GC strings). | **OPEN** |

---

## What Actually Holds Up (Do Not Break)
- **Vault Encryption (`Vault.cs`):** `[2/2]` AES-256-GCM with full header AAD, PBKDF2-600k + Win32 DPAPI combined via HKDF-SHA256, atomic temp-file writes; loading a vault leaves zero extra password copies.
- **Zero-Network Purity:** `[2/2]` Zero `System.Net` / `HttpClient` / socket / WebView2 / NuGet dependencies.
- **Byte-for-Byte Reproducible Build:** `[1/2 Opus]` Confirmed deterministic compilation when built from the committed tag.
- **No Handles Opened on Game Processes:** `[1/2 Opus]` Preflight check only reads process names.
