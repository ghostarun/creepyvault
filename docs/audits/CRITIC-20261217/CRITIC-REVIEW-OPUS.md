# Critic Review: CreepyVault v1.1.1 (Opus)

| Field | Value |
|---|---|
| Audit date/time | 2026-12-17 04:29 IST (+05:30) |
| Critic | Claude Opus 5.5 (`claude-opus-5-5`, effort `max`), single family, independent. The sibling `CRITIC-REVIEW-ASTRA.md` was deliberately **not** opened. |
| Target | Tag `v1.1.1` = commit `80ff15f`, shipped `release/CreepyVault.exe` SHA256 `ae3b8660…ac367` |
| Bar | 10 = "ready to hand to friends in the CreepyWatch Discord" |
| Mode | Read-only. One file written: this report. All builds and probes ran in a session scratchpad from a `git archive` snapshot of the tag. |

---

## 1. Executive Verdict

### Headline score: **3 / 10**

This score is weighted to the stated bar (sharing with friends plus core switching reliability). It is **not** an average of the dimension scores below.

| KPI | Value |
|---|---|
| Findings | **1 P0 · 8 P1 · 11 P2 · 7 P3** (27 total) |
| Password copies left in memory after the app's own "wipe" | **9 base64 copies** after `VaultStore.Save` + `Dispose`, and **6 UTF-16 copies** after the password editor's `Extract…AndClear` + `ZeroMemory`. Same result in 3 of 3 full-memory dump runs. The Load path is clean (0). |
| Whether a friend can verify the binary | Building **tag v1.1.1** gives `d49177…`, which does **not** match the shipped `ae3b86…`. Only a build stamped with the *parent* commit `09c05ac` (v1.1.0) matches byte-for-byte. The patch-log hash for the zip is also wrong (the 11th hex character, `b` vs `f`). |
| Calibration coverage of auto-login | 1 machine · 100 % DPI (AppliedDPI = 96, 1920×1080) · English client · **0** automated tests of the auto-login state machine |
| Release velocity | **4 tagged releases in 38 minutes** (03:30 → 04:08 IST). Two of them exist to fix breakage that shipped as "N/N PASS". |

**Verdict for Tarun.** The vault core is real engineering:

- AES-256-GCM with the full header as authenticated data
- PBKDF2-600k combined with DPAPI through HKDF
- Atomic fsync'd writes
- No network code
- A build that reproduces bit-for-bit from source

Almost everything wrapped around that core falls short of the "give it to friends" bar. The Battle.net auto-login is on by default. It checks focus once, then blind-pastes the password and presses **Enter** into whatever window is focused at that moment, so a friend who alt-tabs to Discord can post their password to a channel. The docs say it "never pastes into another app".

Other problems with the auto-login:

- It reports **success** when Blizzard rejects the password. In real Battle.net logs, the rejection is followed 25 ms later by a screen re-render that the last-match-wins parser keeps instead of the error.
- It can type the selected account's password into a *different* account's cached "Welcome back" screen.
- It was calibrated on one 100 %-DPI screen.

Problems elsewhere in the app:

- Idle auto-lock crashes the Add/Settings dialogs, and silently drops edits, if the user takes more than 2 minutes.
- Every alt email is written in plaintext into `Battle.net.config`. This is on by default, but the CHANGELOG calls it "opt-in".

A friend's first run is .NET 11 (unnecessary: the source compiles on .NET 10 LTS with 0 errors) plus an unsigned binary. That binary has to get past SmartScreen and Smart App Control, and its behaviour pattern resembles an infostealer to antivirus heuristics. It arrives in a zip with no source and no checksums, and the README points to files that aren't in the zip.

Several headline claims are **false or misleading** when tested directly: "never pastes into another app", "memory wiped on lock", "zero plaintext on disk", "Esc anytime", and "opt-in prefill". Fix the P0 and the P1s before anyone else runs this.

---

## 2. Ranked Flaw Ledger (P0 → P3, Importance × Relevance)

All `file:line` references point to tag **v1.1.1**. A `git archive` snapshot of the tag is identical to the files read, apart from line endings.

| Rank | Sev | Flaw | Exact Evidence | Why It Matters Now | Done-When |
|---|---|---|---|---|---|
| 1 | **P0** | **Time-of-check/time-of-use (TOCTOU) keystroke injection.** Focus is verified once, then Ctrl+A → Ctrl+V → **Enter** go to whatever window has focus at that moment. Nothing re-checks focus between keys and nothing blocks the user's own input. The password can land in **and be sent from** Discord or any other app. | `BattleNetAutoLogin.cs:208` (single check) → `:211` Ctrl+A → 60 ms → `:213` Ctrl+V → 140 ms → `:215` Enter. The email step has the same pattern at `:125`→`:128-132`. A grep of `src` finds no `BlockInput`, `RegisterHotKey` or UI Automation (UIA). Auto-submit defaults to ON (`Vault.cs:27`). The docs claim "never pastes into another app" (`docs/patches/v1.1.0-…md:15`). | The users are Discord-native and wait about 5 s with nothing to do while the flow runs, so they may alt-tab or click. One misfire posts a password publicly. Per-run probability is low; the consequence is catastrophic; the fix is cheap. | The password is set through UIA `ValuePattern` on the verified Battle.net password element, or with `WM_PASTE` to a verified HWND. Foreground and focused element are re-verified immediately before **every** injected input, and Enter is never sent without that check. A regression test uses a decoy window that steals focus mid-sequence. The "never" claim is removed until that test passes. |
| 2 | P1 | **Rejected password reported as success.** The parser keeps only the last matching line in each 180 ms poll. A rejection followed by a password-screen re-render reads as `PasswordReady`. Unknown states such as `Legal` or `Login*` challenge variants are ignored or misclassified. The 8 s timeout returns **`Ok=true` "Submitted … (clipboard wiped)"**. | Code: `BattleNetAutoLogin.cs:273-305` (last match overwrites); `:295` (`state=Login` prefix match); `:229-254` (step 4 has no branch for PasswordReady or unknown states; `:254` returns Ok=true); `:364-374` (`ReadToEnd` can split a line mid-write). Probe A: `INVALID_PASSWORD`+`LoginCredential` gives `PasswordReady`; `state=LoginChallenge` gives `EmailReady`; a line split across two polls gives `None`, then `None`. Real Battle.net log (tokens only): `error:INVALID_PASSWORD +3863ms → load:200:LoginCredential +3888ms`; `load:200:Legal` was also observed. | The two events are 25 ms apart inside a 180 ms poll, so about 86 % of wrong-password runs report success. The status line, which is the tool's main feedback channel, is wrong. | The parser processes events in line order and never collapses them. `INVALID_PASSWORD`, unknown states and `Legal` count as failure, and a timeout produces a warning. A test drives `CompleteLoginCoreAsync` with a fake log containing the real 25 ms sequence. |
| 3 | P1 | **Password typed into another account's cached screen.** Step 1 accepts `PasswordReady` without proving the password screen belongs to the selected login. | `BattleNetAutoLogin.cs:94` and `:111` (PasswordReady skips the email step); `:179-215`. The cookie reset only runs when Prefill is ON, and its failure is silent: it just omits a status note (`LauncherGuard.cs:160-179`, `:254-288`). The Prefill and Auto-submit toggles are independent (`Dialogs.cs:365-384`). The project's own root-cause note says Battle.net redirects a cached session straight to `/login/en/password` (`docs/patches/v1.0.1-…md:11`). | With Prefill OFF, or a locked `Cookies` file, the selected account's password is submitted against a *different* account. That burns failed-attempt counters or triggers a lockout, and the error message ("check saved credentials") blames the wrong thing. | Auto-login requires the `EmailReady` path for this login, or reads the displayed email through UIA and matches it. It aborts when the cache reset failed, or when Prefill is OFF while Auto-submit is ON. Both cases are tested. |
| 4 | P1 | **Idle auto-lock fires under open modal dialogs.** This causes a `NullReferenceException` in Add, Settings and Delete. In Edit, the change is silently discarded while the app reports "Updated X". | `MainForm.cs:533`→`:536`→`:551`: `_session` is null-checked before `ShowDialog` and dereferenced after it. Edit at `:562-579` calls `SaveCurrentSession`, which does nothing when locked (`:761`). Settings `:725-731`, Delete `:586-594`. The WinForms timer keeps ticking inside modal loops (`:803-810`). Keystrokes in the dialog never reach `KeyPreview` (`:64`, `:887-889`). Default idle time is 2 min (`Vault.cs:24`). | A friend adding an account while looking up the password (over 2 minutes) gets a crash dialog and loses the credential they typed. Edits vanish silently. | The idle timer pauses while any modal is open, or dialog input counts as activity. `_session` is re-checked after every `ShowDialog`. "Updated" appears only after a successful Save. A UI test runs with a 1-minute auto-lock. |
| 5 | P1 | **Plaintext alt-email accumulation.** Every switched-to email is prepended to `%APPDATA%\Battle.net\Battle.net.config` `SavedAccountNames` and never removed. This is on by default, but documented as "opt-in". It also forces `AutoLogin=false` for every account. | `LauncherGuard.cs:303-319`; default `Vault.cs:26`; CHANGELOG says "opt-in" (`CHANGELOG.md:62`). Probe C: after 4 switches, `main,alt3,smurf2,alt1` are all retained. On the dev box: **6** entries, `AutoLogin=false` (counted only; no values read out). | The file holds a linkable main↔smurf list that infostealers can read. Battle.net also shows it in the login dropdown to anyone at the PC. This contradicts "Zero plaintext on disk". | Default OFF. Write only the target email (replace, don't accumulate) and remove it after login. Document the side effect and correct the CHANGELOG and README. |
| 6 | P1 | **Auto-login is pixel-fraction blind clicking calibrated on one 100 %-DPI machine.** The "expanded window" gate is measured in physical pixels. | `BattleNetAutoLogin.cs:21`, `:359-362`; click targets `:122-123` (0.335), `:171-172` (0.498), `:205-206` (0.398), `:247-248` (0.550). Calibration claim: `CHANGELOG.md:21`. Dev box: AppliedDPI = 96 at 1920×1080. Probe: the 500 px gate equals **333** logical px at 150 % and **250** at 200 %. Real logs show the window resizing 3–4 times per screen. | Most friends' laptops run at 125–150 %, and the login page layout is controlled by Blizzard's server. A misaimed fallback click can hit "Legal" or "Forgot password". | Targets are found by UIA element, or a verified matrix covers 100/125/150/175 % with layout-change detection. Abort instead of clicking blind. |
| 7 | P1 | **Friends cannot verify what they run.** The zip contains only the exe and README (no source, no `SHA256SUMS`). The README's verify and audit paths don't exist inside the zip. The patch-log zip hash is wrong. The exe's provenance stamp names v1.1.0's commit. Building the tag does **not** reproduce the shipped hash. | Zip listing: `CreepyVault.exe`, `README.md`. `README.md:41-54`; `build-release.ps1:46-51`. `docs/patches/v1.1.1-…md:21` says `…287b48…`; `release/SHA256SUMS.txt:2` and the actual file say `…287f48…`. `ProductVersion = 1.1.1+09c05ac…` (the v1.1.0 commit). Probe: build stamped `09c05ac` → `ae3b86…` (exact match); build stamped `80ff15f` (the tag) → `d49177…`. No `global.json`. | Repo is private (per brief; not verified). A hash shipped through the same channel as the binary only proves the file wasn't corrupted. The one path that *would* prove authenticity, building the tag, fails for anyone who tries it. | CI builds after tagging, so `SourceRevisionId` equals the tag commit. A `global.json` pins the SDK. Checksums are signed or attested. The zip includes `SHA256SUMS` and a source link. Fix the typo, and point README paths at the zip layout. |
| 8 | P1 | **Unsigned binary with an infostealer-like behaviour profile.** Expect SmartScreen "Unknown publisher", a hard block on Smart App Control PCs, and antivirus heuristic risk. | `Get-AuthenticodeSignature` returns **NotSigned**. Behaviours: `CryptUnprotectData` (`Vault.cs:468-476`); deletes Chromium `Network\Cookies` (`LauncherGuard.cs:231-239`); rewrites the launcher config (`:316-319`); `SendInput`/`AttachThreadInput` (`BattleNetAutoLogin.cs:321-333`, `:432`, `:450`); kills processes (`LauncherGuard.cs:359`). Local Defender shows 0 detections, but that is the dev box: exclusions can't be read without admin, and Smart App Control is off there. | Friends would have to be taught to click "Run anyway" on a *credential* tool, and some can't run it at all. | Authenticode-sign the exe. Test on a clean Windows 11 VM with Defender and Smart App Control on. Submit a false-positive report if it's flagged, and document the expected prompts. |
| 9 | P1 | **Requires .NET 11 Desktop Runtime**, an STS release about one month past GA. The v1.1.1 source compiles on **.NET 10 LTS with 0 errors and 0 warnings**. | `CreepyVault.csproj:4`, `:20`; runtimeconfig requires 11.0.0; `README.md:60`. Probe: `net10.0-windows` build succeeded with 0 errors and 0 warnings. | Nearly every friend hits a runtime-install prompt on first launch. | Retarget to `net10.0-windows`, or ship self-contained. Put the prerequisite at the top of the zip README. |
| 10 | P2 | **"Memory wiped" is false in practice.** The Save path leaves base64 copies of passwords, and password entry leaves UTF-16 strings. | Full-memory self-dump probe, 3 of 3 runs. After `Save` + `Dispose`: **9** base64 `pwB64` copies. The cause is internal buffer growth in `Utf8JsonWriter`/`MemoryStream`; only the final buffer is zeroed (`Vault.cs:331-369`). After `ExtractPasswordUtf8AndClear` + `ZeroMemory`: **6** UTF-16 copies (`Dialogs.cs:116-123`; the same `.Text` pattern appears at `MainForm.cs:350-360` and `:419-424`). The clipboard's global memory is never zeroed (`SecureClipboard.cs:132`). No pinned buffers or `VirtualLock` anywhere (grep). | These claims are what friends will trust: `README.md:25` and the in-app line "Memory wiped on lock" (`MainForm.cs:196`). | Serialize into a pre-sized buffer that is zeroed on growth. Read passwords through pinned `char[]` instead of `.Text`. Reword the claims to "best-effort". |
| 11 | P2 | **DPAPI threat model and vault portability are not disclosed, and there is no backup or export.** | DPAPI-only mode uses a constant entropy that is visible in the public binary (`Vault.cs:124`), so any process running as the same user can decrypt the vault. It also auto-unlocks on launch (`MainForm.cs:93`, `:401-404`), which makes idle auto-lock cosmetic. The default mode is Double-Locked (`MainForm.cs:132`), which binds the vault to this Windows profile: it is unrecoverable after a reinstall, a new PC or an admin password reset. Export is only listed as "Unreleased" (`CHANGELOG.md:11`). | Infostealers are the main threat in gaming communities, and friends reinstall Windows. | The setup screen states each mode's threat model. Add an encrypted, passphrase-only export. Label DPAPI-only as "convenience". |
| 12 | P2 | **The game guard misses the LoL client (champ select) and other launcher games**, while the indicator still says "Safe". | `LauncherGuard.cs:13-19`. Probe B: with `LeagueClient`/`LeagueClientUx`, `LoR`, `Diablo IV`, `Wow`, `cod` or `Hearthstone` running, the switch is **allowed**. The indicator reads "● Safe · Offline" (`MainForm.cs:821-834`). | Killing the Riot Client during champ select counts as a dodge, with a penalty. Other Blizzard games lose Battle.net mid-session. | Guard `LeagueClient*`, LoR and the other Blizzard titles, and warn when the state is unknown. |
| 13 | P2 | **No working abort while keys are being injected.** Esc only reaches CreepyVault, and the flow keeps CreepyVault in the background. | Esc is handled through `KeyPreview` only (`MainForm.cs:912-916`). The flow forces Battle.net to the foreground (`BattleNetAutoLogin.cs:114`, `:169`, `:192`, `:245`). No `RegisterHotKey` (grep). Docs: "Cancel / Esc anytime" (`README.md:30`). | The safety stop users expect does not exist at the moment it matters. | A global hotkey (`RegisterHotKey`) and any physical input abort the flow. Fix the docs. |
| 14 | P2 | **UI uses fixed pixel layout with point-sized fonts and no auto-scaling**, so elements overlap at 125 % and above. | Probe: `AutoScaleMode = Inherit`, `AutoScaleDimensions = 0×0`. Computed overlaps: the vault header title's bottom reaches **39 / 45 px** against the mode label at 33 (125 / 150 %, `MainForm.cs:211-214`). Setup title 53 / 59 vs subtitle at 50 (`:124-127`). Unlock title 55 / 61 vs mode label at 54 (`:175-179`). List-row heading 38 vs subline at 34 at 150 % (`:872-884`). | A clipped UI is the first impression on friends' laptops. | Set `AutoScaleMode = Dpi` with `AutoScaleDimensions`, or use layout panels. Check screenshots at 100 / 125 / 150 / 200 %. |
| 15 | P2 | **Failure paths are dead ends.** A failed DPAPI auto-unlock shows a **blank window**. Save and IO exceptions are unhandled. There is no crash handler and no reset or recovery UI. | `MainForm.cs:401-405`: `TryUnlockVault` failure never calls `ShowPanel`, and all panels start hidden (`:115`, `:171`, `:207`). `SaveCurrentSession` (`:759-763`) and `Vault.cs:210-220` have no try/catch and no retry, e.g. when antivirus holds the `.tmp` file. `Program.cs:19-20` registers no `ThreadException` or `UnhandledException` handler (grep). | A profile restore or a corrupted vault leaves a blank app. A disk or antivirus hiccup shows the stock WinForms crash dialog, and memory no longer matches disk. | `ShowPanel` runs on every unlock outcome. Save is wrapped with retry and a user-facing message. A global handler wipes the clipboard and session. Add a "reset vault" path. |
| 16 | P2 | **The clipboard exposure window and third-party clipboard sync are not covered.** | The password stays on the clipboard for about **670 ms** of fixed delays per auto-login (`BattleNetAutoLogin.cs:200-220`; about 580 ms for the email, `:117-137`), and 12 s per Copy Pass (`Vault.cs:25`). The exclusion formats are honoured only by Windows and cooperating apps, and their `SetClipboardData` results are ignored (`SecureClipboard.cs:61-63`, `:112-116`). | RDP, Parsec, AnyDesk, VM tools, Phone Link and clipboard managers can capture the password. | Check that the flag writes succeed. Shorten the dwell time. Warn about clipboard-sync tools. Prefer setting the field directly through UIA over using the clipboard. |
| 17 | P2 | **The tests check strings, not the product.** No test drives `CompleteLoginCoreAsync`, the UI flows or the Riot switch. The live-test check is nearly vacuous, and some test names overclaim. | 19 tests (`tests/Program.cs:21-39`). The "state machine" test only re-parses whole files (`:473-518`). The "zeroes memory" test asserts a reference swap, not zeroing (`:301-315`). The live check passes on everything except "Timed out" and "Could not focus" (`:673-675`). The live test sends a dummy login to Blizzard's production servers (`:660-669`). `TestSecureClipboard` overwrites the real clipboard (`:564-592`). | "19/19 PASS" shipped a broken Riot switch (v1.1.1). "16/16" shipped an auto-login that got stuck after the first switch (v1.1.0). | Build a fake-window and fake-log harness for the async flow. Add a Riot process-list test. Each check asserts the exact expected outcome. |
| 18 | P2 | **The release process is unreliable.** Four releases shipped in 38 minutes, the default version mislabels the zip, and the release commit swept in unrelated files. | `git log`: v1.0.1 03:30 → v1.1.0 03:39 → v1.1.1 03:56 → v1.1.2 04:08 IST. `build-release.ps1:7` defaults to `1.0.0`, and the README invokes the script without `-Version` (`README.md:67`), which produces `CreepyVault-v1.0.0-…zip`. `docs/patches/README.md:20` still says "14/14". The v1.1.2 commit `de1b666` included the **in-progress** `docs/audits/…/CRITIC-REVIEW-ASTRA.md`. | Each "verified" release fixed the one before it, so a friend could easily grab a broken build. | Make the version parameter required. Stage files explicitly. Add a release checklist with a real-client smoke test on Riot and Battle.net. |
| 19 | P2 | **ToS and account-security exposure is not documented.** | The UI suggests "Valo Smurf" and "Diamond Tank · SoloQ" (`Dialogs.cs:154`, `:192`). The tool automates Blizzard's client with synthetic input. Every switch wipes the login cookies (`LauncherGuard.cs:226-252`), so each login looks like a fresh device; how Blizzard's security checks react is **[UNVERIFIED]**. "Personal scope" (`README.md:37`) is not enforced. Storing a friend's account is account sharing, which both Blizzard's and Riot's terms prohibit. | Friends' accounts are at risk, and the tool is distributed under the group's name. | Add a ToS section to the README. Use neutral placeholders. Consider auto-submit OFF by default. |
| 20 | P2 | **The v1.1.1 Riot "Safe Switch" did not close the modern `Riot Client.exe` UI process.** Beyond that, the Riot flow is manual: the user has to sign out by hand. | v1.1.1 process list: `LauncherGuard.cs:146-148`. Fixed in v1.1.2 (`de1b666`, which adds `Riot Client` and `RiotClientCrashHandler`), with **no test added**. Sign-out hint: `:202-204`. | Switching was broken on half of the advertised platforms in v1.1.1. | Verify v1.1.2 on a real Riot install, add a test, and describe Riot support honestly as "relaunch + clipboard helper". |
| 21 | P3 | **Launcher identity is checked by process name only, and unsigned fallback paths on D:\ are trusted.** | `BattleNetAutoLogin.cs:391-399` (`ProcessName == "Battle.net"`) and the title match at `:347`. Fallback paths `LauncherGuard.cs:78-84` and `:101-107`; the root of a secondary drive is often writable by any user. `Process.Start` at `:189-194`. | Any process or window with the right name receives the typed credentials, and a planted launcher gets executed. | Verify the image path and the Blizzard Authenticode signer before launching or typing. |
| 22 | P3 | **Input edge cases:** swapped mouse buttons, an elevated Battle.net, and `AttachThreadInput` against a hung thread. | `SendInput` LEFTDOWN at `BattleNetAutoLogin.cs:427-432` probably acts as a right-click for left-handed users **[UNVERIFIED]**. UIPI silently blocks `CloseMainWindow`, `Kill` and input to an elevated Battle.net (`LauncherGuard.cs:337`, `:359`). `AttachThreadInput` (`BattleNetAutoLogin.cs:321-324`) plus `Sleep(120)` runs on the UI thread (`:336`). | Silent failures or a frozen UI on some PCs. | Detect elevation, check `SM_SWAPBUTTON`, and add timeouts. |
| 23 | P3 | **SecureClipboard state is shared between threads without synchronization**, and there is an exit race. | `_ownedSequenceNumber` (`SecureClipboard.cs:16`, `:70`, `:81-83`) is written by the worker (`BattleNetAutoLogin.cs:117`, `:137`, `:200`, `:220`) and the UI thread (`MainForm.cs:107`, `:776`, `:787`). `OnFormClosing` clears the clipboard before the worker's `finally` runs. | A countdown expiring mid-paste can wipe the clipboard. A rare interleaving leaves a secret untracked. | Marshal all clipboard operations to one thread, and wait for the worker to cancel before exit. |
| 24 | P3 | **KDF and DPAPI work runs on the UI thread.** | `MainForm.cs:368`, `:428`, `:762` → `Vault.cs:171`, `:184`, `:271`, `:290`. Probe: **63–76 ms** per Save or Load on this CPU, on every add, edit, delete or settings change. | Visible hitches on low-end laptops. | Run in `Task.Run` with a busy state. |
| 25 | P3 | **English-only and locale assumptions.** | Window title "Battle.net Login" is hard-coded (`BattleNetAutoLogin.cs:347`, `:387`). Click fractions were measured on the `/login/en/` layout. | Non-English clients may never match, or the targets may shift **[UNVERIFIED]**. | Match the window independently of locale (class, owner and UIA). |
| 26 | P3 | **A third-party config file is rewritten wholesale, with no backup.** | `LauncherGuard.cs:297-319` re-serializes the whole file. Probe: `&` becomes `\u0026` and `á` becomes `\u00E1`. | Benign today; brittle if Battle.net's parser changes. | Make a minimal edit, or back up and restore. |
| 27 | P3 | **Polish and governance.** | The author's handle `ghostarun#1234` is a UI placeholder (`Dialogs.cs:162`). No LICENSE or SECURITY.md. A second instance shows a message box but doesn't focus the first (`Program.cs:9-17`). The passphrase minimum is 8 characters with no strength feedback (`MainForm.cs:350`). | Small trust and UX papercuts for friends. | Neutral placeholder, add a LICENSE, activate the existing window, add a strength hint. |

---

## 3. Claim-vs-Reality Honesty Audit

| # | Claim (source) | Actual Ground Truth | Verdict |
|---|---|---|---|
| 1 | "Verifies GetForegroundWindow() … before sending Ctrl+A / Ctrl+V / Enter — never pastes into another app" (`docs/patches/v1.1.0-…md:15`; paraphrased at `README.md:30`) | Focus is checked once, then three key chords go out over about 200 ms with no re-check and no input block (`BattleNetAutoLogin.cs:208-215`). | **False** |
| 2 | "Zero plaintext on disk." (`README.md:19`) | True for `vault.bin`. But Safe Switch writes every alt email in plaintext to `Battle.net.config` and never removes them (`LauncherGuard.cs:303-319`; 6 entries on the dev box). | **Hidden Problem** |
| 3 | "opt-in Battle.net `SavedAccountNames` email prefill" (`CHANGELOG.md:62`) | Defaults to `true` (`Vault.cs:26`); the setting is ON for every new vault. | **False** |
| 4 | "Passwords stay in `byte[]` buffers wiped via ZeroMemory on lock/exit" (`README.md:25`); "Memory wiped on lock" (`MainForm.cs:196`) | The `byte[]` copies are wiped, but the dump probe found 9 base64 copies after Save and 6 UTF-16 copies from the password editor. Only the Load path is clean. | **False** (as stated) |
| 5 | "`Cancel` / `Esc` anytime" (`README.md:30`) | Esc is only seen when CreepyVault has focus, and the flow keeps Battle.net in the foreground. There is no global hotkey. The Cancel button works only if the user clicks back into CreepyVault. | **Misleading** |
| 6 | "Watches Battle.net's own local log for `state=Login` → `state=LoginCredential` … pauses cleanly on Authenticator" (`README.md:30`) | The Authenticator mapping is real (`load:200:Authenticator` appears in real logs). But last-match-wins hides `INVALID_PASSWORD` (25 ms gap seen in real logs), `Legal` and challenge states, and the timeout returns `Ok=true` (`:254`). | **Hidden Problem** |
| 7 | "Gracefully closes only the idle launcher (`Battle.net.exe` or `RiotClientServices.exe`)" (`README.md:30`) | It sends `CloseMainWindow`, then `Kill` after 3.5 s (`LauncherGuard.cs:344-366`) without checking whether the launcher is idle. The v1.1.1 Riot list misses `Riot Client.exe`. | **False** |
| 8 | "100% Anti-Cheat & Launcher Safe … Hard-blocks switching whenever …" (`README.md:27-29`) | Only 4 process names are guarded. LoL champ select, LoR, Diablo IV, WoW, CoD and Hearthstone are not (probe B). | **Misleading** |
| 9 | "Physically Zero-Network … (Returns zero matches.)" (`README.md:9-16`) | Re-ran the exact command: 0 matches. P/Invoke targets are only `crypt32`, `dwmapi`, `kernel32` and `user32`, with 0 NuGet packages. This is grep-level proof only. | **Fair** |
| 10 | "AES-256-GCM with fresh random 96-bit nonce per save and full header AAD" (`README.md:20`) | Confirmed at `Vault.cs:158-208`. A fresh salt and key are also generated per save. The tamper tests are reasonable. | **Fair** |
| 11 | "PBKDF2-HMAC-SHA256 (600,000 iterations) + CryptProtectData combined via HKDF-SHA256" (`README.md:22`) | Confirmed at `Vault.cs:119`, `:179-186` and `:316-329`; about 65–76 ms per derivation on this CPU. | **Fair** |
| 12 | "Windows DPAPI Only: Instant unlock bound to your Windows user account" (`README.md:24`) | True, but any same-user process can decrypt the vault, it auto-unlocks on launch, and every DPAPI-bound mode (including the default) is unrecoverable after a reinstall, with no export. | **Hidden Problem** |
| 13 | "Configurable idle auto-lock (default 2 min)" (`README.md:25`) | It fires under open dialogs, causing a NullReferenceException or a silently discarded edit (`MainForm.cs:551`, `:577`, `:731`, `:803-810`). | **Hidden Problem** |
| 14 | "Secrets never appear in Win+V Clipboard History or Windows Cloud Sync" (`README.md:34`) | The correct formats are set, but the results of those writes are not checked. Third-party clipboard sync is out of scope. | **Fair** (narrowly) |
| 15 | "Zero Background Polling … `0.00%` CPU while gaming" (`README.md:31`) | No process-polling timer exists; a 500 ms UI timer always runs. No measurement exists for the 0.00 % figure. | **Fair** (unmeasured) |
| 16 | "5-Minute Friend Audit … Every file in `src/CreepyVault/` is short and direct" (`README.md:41-48`) | The list omits `BattleNetAutoLogin.cs`, the 570-line file that holds all the `SendInput`/`AttachThreadInput` code. `src` totals 3,163 lines, and the zip ships no source at all. | **Misleading** |
| 17 | "Verify a downloaded release binary against `release/SHA256SUMS.txt`" (`README.md:50-54`) | The zip has no `SHA256SUMS`, and the `.\release\` path doesn't exist in it. A hash from the same channel can't prove authenticity. The tag does not rebuild to the shipped hash. | **Misleading** |
| 18 | Patch log: zip SHA256 `6ccf12b287b48…` (`docs/patches/v1.1.1-…md:21`) | The actual hash and `SHA256SUMS.txt` say `6ccf12b287f48…`. The exe hash on line 20 matches. | **False** |
| 19 | "`19/19` PASS" (`CHANGELOG.md:24`) | The count of 19 `Run()` calls is correct (the suite was not executed; see Limits). No test covers the auto-login flow, the UI or the Riot switch, and v1.1.1 shipped a broken Riot close list under this "19/19". | **Hidden Problem** |
| 20 | "Live 3-cycle stress test **3/3 PASS** … including live end-to-end email click → paste → submit transition" (`CHANGELOG.md:25`) | The cycle-3 check (`tests/Program.cs:673-675`) passes on every outcome except "Timed out" and "Could not focus", including a hidden `INVALID_PASSWORD` and "password screen did not load". | **Misleading** |
| 21 | "Calibrated … via live window capture on Battle.net's `388×664`/`388×643` … window" (`CHANGELOG.md:21`) | True, but only on one 1920×1080 screen at 100 % (AppliedDPI = 96). There is no test matrix across DPI settings. | **Hidden Problem** |
| 22 | "Pastes via Win+V-hidden SecureClipboard and wipes immediately (`~320ms`)" (`docs/patches/v1.1.0-…md:16`) | In v1.1.1 the fixed delays alone keep the password on the clipboard for about 670 ms (`BattleNetAutoLogin.cs:200-220`). | **Out of Date** |
| 23 | "Build portable … `.\scripts\build-release.ps1`" (`README.md:66-67`) | Without `-Version`, the script names the zip `CreepyVault-v1.0.0-…zip` (`build-release.ps1:7`, `:43`). | **Misleading** |
| 24 | "Riot Client uses safe clipboard-only flow" (`README.md:30`) | True: no synthetic input is sent to Riot. But the user has to sign out manually (`LauncherGuard.cs:202-204`), and the v1.1.1 close list was broken. | **Fair** (with caveats) |
| 25 | Release workflow "(`14/14` PASS …)" (`docs/patches/README.md:20`) | The suite has 19 tests. | **Out of Date** |

---

## 4. Dimension Scorecard (0–10, target = 10)

| Dimension | Score | Justification |
|---|---:|---|
| Crypto & Memory Hygiene | **6** | The crypto core is roughly 8/10: GCM with header AAD, fresh salt/nonce/key per save, PBKDF2 combined with DPAPI through HKDF, atomic fsync'd writes, and a clean Load path. Memory hygiene is roughly 4/10: 9 + 6 password copies survived the app's own wipe. The DPAPI-only threat model and the lack of a backup are not disclosed. |
| Launcher/Auto-Login Reliability | **3** | Blind pixel clicks calibrated at a single DPI. A last-match-wins parser hides rejections (confirmed against real logs). Cross-account password submission. Default `Ok=true` on timeout. The Riot switch was broken in v1.1.1. Auto-lock crashes open dialogs. |
| Privacy & Anti-Cheat Safety | **4** | Anti-cheat hygiene is good: no handles to game processes, no input sent to Riot, and the game guard is re-checked. But the TOCTOU paste can send a password to another app, alt emails accumulate in plaintext (default ON), the clipboard is exposed to sync tools, and LoL champ select is unguarded. |
| Friend-Sharing Readiness | **2** | Gratuitous .NET 11 requirement, unsigned binary, SmartScreen and Smart App Control friction, an antivirus-heuristic behaviour profile, a zip with no source or checksums, wrong README paths, UI clipping at ≥125 %, no backup, and English/100 % DPI assumptions. |
| Auditability & Code Quality | **5** | Small, dependency-free, readable code, and a **bit-exact reproducible** build. But the reproduction requires a parent-commit stamp, there is no `global.json`, the test checks are weak for the risky paths, the patch-log hash has a typo, the README audit guide omits the riskiest file, and the release commit swept in an unrelated file. |

---

## 5. What Actually Holds Up (Do Not Break), and Top Prioritized Fixes

### Keep (verified invariants)

1. **Vault format and crypto** (`Vault.cs:148-329`):
   - AES-256-GCM, with the whole header (mode, iterations, salt, wrapped key) as authenticated data.
   - A fresh random salt, nonce and key on every save.
   - PBKDF2-SHA256 at 600k iterations, with a 100k floor enforced on load.
   - DPAPI and PBKDF2 combined through HKDF, so both factors are required.
   - Writes go to `.tmp`, then `Flush(true)`, then an atomic replace.
2. **The Load path really wipes.** The dump probe found 0 base64 residue after Load + Dispose. DPAPI's native output is zeroed before `LocalFree` (`Vault.cs:539-543`).
3. **No network surface.** The README's grep returns 0 matches; there are only 4 Win32 DLL imports and 0 NuGet packages.
4. **Deterministic build.** The shipped `ae3b86…` was reproduced byte-for-byte from source. Keep `Deterministic` and `DebugType=none`.
5. **Anti-cheat hygiene:**
   - Process names come from a system snapshot, so no handles are opened on game processes.
   - No synthetic input is ever sent to Riot.
   - The game guard is re-checked before relaunch and inside the auto-login loops (`LauncherGuard.cs:133-157`; `BattleNetAutoLogin.cs:83`, `:150`, `:195`).
6. **The v1.1.1 log-snapshot fix is correct.** Real logs show one file per launch, and the snapshot logic plus its test hold up.
7. **Clipboard hygiene basics.** The correct Win+V, cloud and monitor exclusion formats are set, and the sequence-checked wipe never overwrites something the user copied afterwards.
8. **The cookie reset is scoped to `common`**, so per-account caches and the GPU cache survive. Authenticator detection matches the real log state.

### Top prioritized fixes

1. **(P0) Replace clipboard paste plus synthetic keys with UIA**, setting the value on the verified Battle.net password element. If that isn't possible, re-verify foreground and focus immediately before every injected input, never press Enter automatically, and add a global hotkey abort. Remove the "never pastes" claim until a decoy-focus test passes.
2. **(P1) Make the auth state machine honest.** Process events in line order. Treat `INVALID_PASSWORD`, `Legal` and unknown states as failures, and a timeout as a warning. Refuse to type a password unless this login came through the `EmailReady` path (or the displayed email matches) and the cache reset succeeded. Drive `CompleteLoginCoreAsync` in tests with the real log sequences recorded here.
3. **(P1) Fix auto-lock versus modal dialogs** (pause the timer and re-check `_session`), surface Save failures, and add a global handler that wipes the clipboard and session.
4. **(P1) Make `SavedAccountNames` prefill off by default, replace instead of accumulate, and clean up after login.** Correct "opt-in" and "zero plaintext on disk".
5. **(P1) Distribution:**
   - Retarget to `net10.0-windows` (already proven to compile).
   - Sign the exe.
   - Build in CI from the tag, so `SourceRevisionId` equals the tag.
   - Pin the SDK with `global.json`.
   - Ship `SHA256SUMS` and a source link in the zip, and fix the patch-log typo and the default build version.
   - Smoke-test on a clean Windows 11 VM with Defender and Smart App Control on.
6. **(P1/P2) DPI and locale.** Use DPI-aware WinForms scaling, and verify auto-login at 125/150/175 % and on a non-English client, or move fully to UIA.
7. **(P2) Rewrite the claims:**
   - Memory wiping is best-effort.
   - The DPAPI-only threat model.
   - Vault non-portability, plus an **encrypted export**.
   - Real Esc behaviour.
   - Riot is a "relaunch + clipboard helper".
   - The guard covers a limited set of games; add `LeagueClient*` and other titles.
8. **(P2) Release hygiene.** Make the version parameter required, stage files explicitly (no sweeping in audit files), and run a real-client smoke test on Riot and Battle.net before tagging.

### Decisions for Tarun

- **Auto-submit default.** Recommend **OFF** in any build handed to friends until fixes 1–2 land. Copy Login / Copy Pass is safe enough today.
- **Distribution channel.** Either a public repo with signed CI releases that friends can audit and rebuild, or keep it private and accept that friends are trusting the author, not the code. The current README implies the first; the zip delivers the second.
- **DPAPI-only mode.** Hide it from friends' builds, or label it "convenience, no malware protection".

---

## 6. Evidence & Limits

**Inspected directly (all at tag `v1.1.1`, `80ff15f`):**

- Source: `Vault.cs`, `LauncherGuard.cs`, `BattleNetAutoLogin.cs`, `SecureClipboard.cs`, `MainForm.cs`, `Dialogs.cs`, `Program.cs`, `CreepyVault.csproj`
- Tests: `tests/CreepyVault.Tests/Program.cs` and its `.csproj`
- Docs and scripts: `README.md`, `CHANGELOG.md`, `scripts/build-release.ps1`, `.gitignore`, all 4 `docs/patches/*.md` files and the patch index
- Release artifacts: exe, zip, ico, `SHA256SUMS.txt`
- Git: `git log`, tags, `ls-tree`, and `show` of `SHA256SUMS` for each tag

**Read-only probes run.** Every build and probe ran in the session scratchpad from a `git archive` snapshot.

| Probe | Result |
|---|---|
| SHA256 of release, publish and zip-stage artifacts; zip entry hashes | exe `ae3b86…` matches; the zip README is identical to the repo README |
| `Get-AuthenticodeSignature` | NotSigned |
| README zero-network command, re-run verbatim | 0 matches |
| Reproducible build | Stamped with parent `09c05ac`: `ae3b86…` (exact match). Stamped with tag `80ff15f`: `d49177…` |
| `net10.0-windows` compile | Succeeded, 0 errors / 0 warnings. A single-file publish for net10 could not be checked offline (runtime and ILLink packs aren't cached). |
| Probe harness (assembly named `CreepyVault.Tests` to reach `internal` types) | Parser semantics, guard coverage, prefill accumulation, KDF timing, DPI font-height arithmetic, `AutoScaleMode` |
| Full-memory self-dump scans (`MiniDumpWriteDump`), 3 runs each | Save, Load and TextBox entry paths; random sentinels only; dumps deleted afterwards |
| Battle.net logs | Marker **tokens and relative timings only** (no raw lines, no PII) |
| `Battle.net.config` | **Entry count only**; no values read out |
| Defender | Real-time protection, behaviour monitoring and tamper protection on; 0 CreepyVault detections. Exclusions can't be read without admin. |
| Smart App Control | Off on this machine |
| System DPI | AppliedDPI = 96 |

**Not done, and why:**

- **The app was not launched.** The `MainForm` constructor reads `vault.bin`, and DPAPI vaults auto-decrypt, which is off-limits.
- **Battle.net and Riot were not launched**, and no live auto-login was run.
- **The repo's test suite was not executed**, because `TestSecureClipboard` overwrites the live clipboard. The "19/19" claim is therefore unverified by me, though the count is correct.
- **No clean-VM run**, no SmartScreen or Smart App Control run, and no VirusTotal upload (private binary). The antivirus and SmartScreen risk is inferred from behaviour plus the missing signature.
- **DPI overlap is computed, not observed.** The calculation uses `Font.GetHeight` against fixed coordinates.
- Not verified: **non-English clients**, **left-handed mouse settings**, **elevated Battle.net**, Blizzard's account-security response to cookie-fresh logins, **repo visibility** (no network calls; private per the brief), and the **v1.1.2 Riot fix**.

**Concurrency note.** `v1.1.2` (`de1b666`) was committed and pushed at 04:08 IST **during** this audit. It rebuilt `release/CreepyVault.exe` (`b0e61f…`, ProductVersion `1.1.2+80ff15f…`, which repeats the parent-commit provenance pattern) and included the sibling critic's in-progress report. Every citation here is pinned to tag `v1.1.1`. This report is an **untracked** file; a sweeping `git add -A` release would commit it as well.

**Scratch cleanup.** The probe workspace (snapshot, builds, harness) is deleted after this report is written.
