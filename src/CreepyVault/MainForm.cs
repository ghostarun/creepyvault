using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CreepyVault;

internal sealed class MainForm : Form
{
    private const int WmHotKey = 0x0312;
    private const int RiotFillHotkeyId = 0x4356;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkR = 0x52;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly string _vaultPath = VaultStore.DefaultVaultPath;
    private readonly SecureClipboard _clipboard = new();
    private readonly System.Windows.Forms.Timer _uiTimer;

    private VaultSession? _session;
    private AccountPlatform? _platformFilter;
    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private DateTime? _clipboardExpiresUtc;
    private string _clipboardLabel = string.Empty;
    private CancellationTokenSource? _autoLoginCts;
    private bool _switchInProgress;
    private Form? _activeModal;
    private bool _riotHotkeyRegistered;

    private Panel _setupPanel = null!;
    private Panel _unlockPanel = null!;
    private Panel _vaultPanel = null!;

    // Setup controls
    private RadioButton _setupBoth = null!;
    private RadioButton _setupPass = null!;
    private RadioButton _setupDpapi = null!;
    private TextBox _setupPassInput = null!;
    private TextBox _setupConfirmInput = null!;
    private Label _setupError = null!;

    // Unlock controls
    private Label _unlockModeLabel = null!;
    private TextBox _unlockPassInput = null!;
    private Button _unlockSubmitBtn = null!;
    private Label _unlockError = null!;
    private UnlockMode _detectedVaultMode;

    // Vault controls
    private Label _headerModeLabel = null!;
    private Label _preflightLabel = null!;
    private ListBox _accountList = null!;
    private Button _filterAllBtn = null!;
    private Button _filterBnetBtn = null!;
    private Button _filterRiotBtn = null!;
    private Button _switchBtn = null!;
    private Button _copyLoginBtn = null!;
    private Button _copyPassBtn = null!;
    private Button _editBtn = null!;
    private Button _deleteBtn = null!;
    private Panel _statusStrip = null!;
    private Label _statusText = null!;
    private Button _clearClipBtn = null!;

    public MainForm()
    {
        Text = "CreepyVault — Offline Alt Vault";
        MinimumSize = new Size(680, 500);
        Size = new Size(740, 540);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = UiTheme.Bg;
        ForeColor = UiTheme.Text;
        Font = UiTheme.BodyFont;
        KeyPreview = true;
        UiTheme.ApplyAppIcon(this);

        BuildSetupPanel();
        BuildUnlockPanel();
        BuildVaultPanel();

        _uiTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _uiTimer.Tick += (_, _) => OnUiTick();
        _uiTimer.Start();

        Activated += (_, _) =>
        {
            TouchActivity();
            if (_session is not null) RefreshPreflightIndicator();
        };
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized && _session?.Settings.LockOnMinimize == true)
                LockVault("Vault locked on minimize.");
        };
        KeyDown += OnGlobalKeyDown;

        if (!VaultStore.Exists(_vaultPath))
        {
            ShowPanel(_setupPanel);
        }
        else
        {
            PrepareUnlockView(autoTryDpapi: true);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiTheme.ApplyDarkTitleBar(this);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        UnregisterRiotHotkey();
        CancelAutoLogin();
        _uiTimer.Stop();
        _clipboard.ClearIfOwned();
        _session?.Dispose();
        _session = null;
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotKey && m.WParam.ToInt32() == RiotFillHotkeyId)
        {
            TriggerRiotUiaFill();
            return;
        }
        base.WndProc(ref m);
    }

    private void BuildSetupPanel()
    {
        _setupPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Bg, Visible = false };
        var card = new Panel
        {
            Size = new Size(500, 390),
            BackColor = UiTheme.Surface,
            Padding = new Padding(26)
        };
        card.Paint += DrawCardBorder;

        var title = UiTheme.MakeLabel("CreepyVault", font: UiTheme.TitleFont);
        title.Location = new Point(26, 22);
        var sub = UiTheme.MakeLabel("100% offline alt vault for CreepyWatch · zero network · AES-256-GCM", muted: true, font: UiTheme.SmallFont);
        sub.Location = new Point(26, 50);

        var modeHdr = UiTheme.MakeLabel("Choose Unlock Mode", muted: true, font: UiTheme.SmallFont);
        modeHdr.Location = new Point(26, 82);

        _setupBoth = new RadioButton { Text = "Master Passphrase + Windows DPAPI (Double-Locked)", Location = new Point(26, 104), AutoSize = true, Checked = true, ForeColor = UiTheme.Text };
        _setupPass = new RadioButton { Text = "Master Passphrase Only (PBKDF2-SHA256 + AES-256-GCM)", Location = new Point(26, 130), AutoSize = true, ForeColor = UiTheme.Text };
        _setupDpapi = new RadioButton { Text = "Windows DPAPI Only (Zero-Password · Instant Open)", Location = new Point(26, 156), AutoSize = true, ForeColor = UiTheme.Text };

        _setupPassInput = UiTheme.MakeTextBox(password: true, placeholder: "Master passphrase (min 8 characters)");
        _setupPassInput.SetBounds(26, 194, 444, 28);
        _setupConfirmInput = UiTheme.MakeTextBox(password: true, placeholder: "Confirm master passphrase");
        _setupConfirmInput.SetBounds(26, 232, 444, 28);

        EventHandler togglePass = (_, _) =>
        {
            bool needsPass = !_setupDpapi.Checked;
            _setupPassInput.Enabled = needsPass;
            _setupConfirmInput.Enabled = needsPass;
            if (!needsPass) { _setupPassInput.Clear(); _setupConfirmInput.Clear(); }
        };
        _setupBoth.CheckedChanged += togglePass;
        _setupPass.CheckedChanged += togglePass;
        _setupDpapi.CheckedChanged += togglePass;

        _setupError = UiTheme.MakeLabel("", font: UiTheme.SmallFont);
        _setupError.ForeColor = UiTheme.AccentHover;
        _setupError.Location = new Point(26, 268);

        var createBtn = UiTheme.MakeButton("Create Encrypted Vault", primary: true, width: 444, height: 36);
        createBtn.Location = new Point(26, 298);
        createBtn.Click += (_, _) => CreateVaultFromSetup();

        var foot = UiTheme.MakeLabel("Stored locally at %LOCALAPPDATA%\\CreepyVault\\vault.bin", muted: true, font: UiTheme.SmallFont);
        foot.Location = new Point(26, 348);

        card.Controls.AddRange([title, sub, modeHdr, _setupBoth, _setupPass, _setupDpapi, _setupPassInput, _setupConfirmInput, _setupError, createBtn, foot]);
        _setupPanel.Controls.Add(card);
        _setupPanel.Resize += (_, _) => CenterControl(card, _setupPanel);
        Controls.Add(_setupPanel);
    }

    private void BuildUnlockPanel()
    {
        _unlockPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Bg, Visible = false };
        var card = new Panel { Size = new Size(440, 250), BackColor = UiTheme.Surface };
        card.Paint += DrawCardBorder;

        var title = UiTheme.MakeLabel("CreepyVault", font: UiTheme.TitleFont);
        title.Location = new Point(28, 24);

        _unlockModeLabel = UiTheme.MakeLabel("Vault Locked", muted: true, font: UiTheme.SmallFont);
        _unlockModeLabel.Location = new Point(28, 54);

        _unlockPassInput = UiTheme.MakeTextBox(password: true, placeholder: "Enter master passphrase");
        _unlockPassInput.SetBounds(28, 92, 384, 28);
        _unlockPassInput.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TryUnlockVault(); }
        };

        _unlockSubmitBtn = UiTheme.MakeButton("Unlock Vault", primary: true, width: 384, height: 36);
        _unlockSubmitBtn.Location = new Point(28, 134);
        _unlockSubmitBtn.Click += (_, _) => TryUnlockVault();

        _unlockError = UiTheme.MakeLabel("", font: UiTheme.SmallFont);
        _unlockError.ForeColor = UiTheme.AccentHover;
        _unlockError.Location = new Point(28, 184);

        var offlineNote = UiTheme.MakeLabel("Offline · AES-256-GCM · Memory wiped on lock", muted: true, font: UiTheme.SmallFont);
        offlineNote.Location = new Point(28, 212);

        card.Controls.AddRange([title, _unlockModeLabel, _unlockPassInput, _unlockSubmitBtn, _unlockError, offlineNote]);
        _unlockPanel.Controls.Add(card);
        _unlockPanel.Resize += (_, _) => CenterControl(card, _unlockPanel);
        Controls.Add(_unlockPanel);
    }

    private void BuildVaultPanel()
    {
        _vaultPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Bg, Visible = false };

        // Top Header Bar
        var header = new Panel { Dock = DockStyle.Top, Height = 56, BackColor = UiTheme.Surface, Padding = new Padding(16, 10, 16, 10) };
        var title = UiTheme.MakeLabel("CreepyVault", font: UiTheme.TitleFont);
        title.Location = new Point(16, 8);
        _headerModeLabel = UiTheme.MakeLabel("", muted: true, font: UiTheme.SmallFont);
        _headerModeLabel.Location = new Point(18, 33);

        var rightHeader = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 0)
        };
        _preflightLabel = UiTheme.MakeLabel("● Offline Ready", font: UiTheme.SmallFont);
        _preflightLabel.ForeColor = UiTheme.SafeGreen;
        _preflightLabel.Margin = new Padding(0, 8, 14, 0);

        var settingsBtn = UiTheme.MakeButton("Settings", width: 82, height: 30);
        settingsBtn.Margin = new Padding(0, 2, 8, 0);
        settingsBtn.Click += (_, _) => OpenSettings();

        var lockBtn = UiTheme.MakeButton("Lock", width: 68, height: 30);
        lockBtn.Margin = new Padding(0, 2, 0, 0);
        lockBtn.Click += (_, _) => LockVault("Vault locked.");

        rightHeader.Controls.AddRange([_preflightLabel, settingsBtn, lockBtn]);
        header.Controls.AddRange([title, _headerModeLabel, rightHeader]);

        // Filter & Add Bar
        var toolbar = new Panel { Dock = DockStyle.Top, Width = 720, Height = 46, BackColor = UiTheme.Bg, Padding = new Padding(16, 8, 16, 6) };
        _filterAllBtn = UiTheme.MakeButton("All", width: 64, height: 28);
        _filterAllBtn.Location = new Point(16, 9);
        _filterAllBtn.Click += (_, _) => SetFilter(null);

        _filterBnetBtn = UiTheme.MakeButton("Battle.net", width: 88, height: 28);
        _filterBnetBtn.Location = new Point(86, 9);
        _filterBnetBtn.Click += (_, _) => SetFilter(AccountPlatform.BattleNet);

        _filterRiotBtn = UiTheme.MakeButton("Riot", width: 66, height: 28);
        _filterRiotBtn.Location = new Point(180, 9);
        _filterRiotBtn.Click += (_, _) => SetFilter(AccountPlatform.Riot);

        var addBtn = UiTheme.MakeButton("+ Add Account", primary: true, width: 122, height: 28);
        addBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        addBtn.Location = new Point(toolbar.Width - 138, 9);
        addBtn.Click += (_, _) => AddAccount();
        toolbar.Controls.AddRange([_filterAllBtn, _filterBnetBtn, _filterRiotBtn, addBtn]);

        // Bottom Status & Clipboard Bar
        _statusStrip = new Panel { Dock = DockStyle.Bottom, Width = 720, Height = 36, BackColor = UiTheme.Surface, Padding = new Padding(16, 6, 16, 6) };
        _statusText = UiTheme.MakeLabel("Ready · Offline", muted: true, font: UiTheme.SmallFont);
        _statusText.Location = new Point(16, 10);
        _clearClipBtn = UiTheme.MakeButton("Clear Now", width: 82, height: 24);
        _clearClipBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _clearClipBtn.Location = new Point(_statusStrip.Width - 98, 6);
        _clearClipBtn.Visible = false;
        _clearClipBtn.Click += (_, _) =>
        {
            if (_switchInProgress)
            {
                CancelAutoLogin();
                SetStatus("Battle.net auto-login cancelled.", isWarning: true);
            }
            else
            {
                ClearClipboardNow("Clipboard cleared.");
            }
        };
        _statusStrip.Controls.AddRange([_statusText, _clearClipBtn]);

        // Action Bar for Selected Account
        var actionBar = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = UiTheme.Bg, Padding = new Padding(16, 8, 16, 8) };
        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };
        _switchBtn = UiTheme.MakeButton("Safe Switch", primary: true, width: 118, height: 34);
        _switchBtn.Margin = new Padding(0, 0, 8, 0);
        _switchBtn.Click += (_, _) => RunSafeSwitch();

        _copyLoginBtn = UiTheme.MakeButton("Copy Login", width: 98, height: 34);
        _copyLoginBtn.Margin = new Padding(0, 0, 8, 0);
        _copyLoginBtn.Click += (_, _) => CopySelectedLogin();

        _copyPassBtn = UiTheme.MakeButton("Copy Pass", width: 96, height: 34);
        _copyPassBtn.Margin = new Padding(0, 0, 16, 0);
        _copyPassBtn.Click += (_, _) => CopySelectedPassword();

        _editBtn = UiTheme.MakeButton("Edit", width: 68, height: 34);
        _editBtn.Margin = new Padding(0, 0, 8, 0);
        _editBtn.Click += (_, _) => EditSelectedAccount();

        _deleteBtn = UiTheme.MakeButton("Delete", width: 72, height: 34);
        _deleteBtn.Click += (_, _) => DeleteSelectedAccount();

        actionFlow.Controls.AddRange([_switchBtn, _copyLoginBtn, _copyPassBtn, _editBtn, _deleteBtn]);
        actionBar.Controls.Add(actionFlow);

        // Account List Container
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 4), BackColor = UiTheme.Bg };
        _accountList = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Surface,
            ForeColor = UiTheme.Text,
            BorderStyle = BorderStyle.FixedSingle,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 60,
            IntegralHeight = false
        };
        _accountList.DrawItem += DrawAccountRow;
        _accountList.SelectedIndexChanged += (_, _) => { TouchActivity(); UpdateActionButtons(); };
        _accountList.DoubleClick += (_, _) => EditSelectedAccount();
        listHost.Controls.Add(_accountList);

        _vaultPanel.Controls.Add(listHost);
        _vaultPanel.Controls.Add(toolbar);
        _vaultPanel.Controls.Add(header);
        _vaultPanel.Controls.Add(actionBar);
        _vaultPanel.Controls.Add(_statusStrip);
        Controls.Add(_vaultPanel);
    }

    private void CreateVaultFromSetup()
    {
        _setupError.Text = string.Empty;
        UnlockMode mode = _setupBoth.Checked
            ? UnlockMode.PassphraseAndDpapi
            : _setupPass.Checked ? UnlockMode.MasterPassphrase : UnlockMode.WindowsDpapi;

        byte[] passUtf8 = Array.Empty<byte>();
        try
        {
            if (mode != UnlockMode.WindowsDpapi)
            {
                if (_setupPassInput.Text.Length < 8)
                {
                    _setupError.Text = "Master passphrase must be at least 8 characters.";
                    return;
                }
                if (_setupPassInput.Text != _setupConfirmInput.Text)
                {
                    _setupError.Text = "Passphrases do not match.";
                    return;
                }
                passUtf8 = Encoding.UTF8.GetBytes(_setupPassInput.Text);
            }

            _setupPassInput.Clear();
            _setupConfirmInput.Clear();

            var session = new VaultSession { Mode = mode };
            if (passUtf8.Length > 0) session.SetSessionPassphrase(passUtf8);
            VaultStore.Save(_vaultPath, session);
            EnterUnlockedState(session, "Encrypted vault created locally.");
        }
        catch (Exception ex)
        {
            _setupError.Text = ex.Message;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passUtf8);
        }
    }

    private void PrepareUnlockView(bool autoTryDpapi, string? message = null)
    {
        try
        {
            _detectedVaultMode = VaultStore.PeekUnlockMode(_vaultPath);
        }
        catch (Exception ex)
        {
            _unlockError.Text = $"Vault unreadable: {ex.Message}";
            ShowPanel(_unlockPanel);
            return;
        }

        _unlockPassInput.Clear();
        _unlockError.Text = message ?? string.Empty;
        bool needsPass = _detectedVaultMode != UnlockMode.WindowsDpapi;
        _unlockPassInput.Visible = needsPass;
        _unlockSubmitBtn.Text = needsPass ? "Unlock Vault" : "Unlock with Windows Account";
        _unlockModeLabel.Text = $"Unlock Mode: {FormatMode(_detectedVaultMode)}";

        ShowPanel(_unlockPanel);
        if (!needsPass && autoTryDpapi)
        {
            TryUnlockVault();
            return;
        }

        if (needsPass) _unlockPassInput.Focus();
    }

    private void TryUnlockVault()
    {
        _unlockError.Text = string.Empty;
        byte[] passUtf8 = Array.Empty<byte>();
        try
        {
            if (_detectedVaultMode != UnlockMode.WindowsDpapi)
            {
                if (string.IsNullOrEmpty(_unlockPassInput.Text))
                {
                    _unlockError.Text = "Enter your master passphrase.";
                    return;
                }
                passUtf8 = Encoding.UTF8.GetBytes(_unlockPassInput.Text);
                _unlockPassInput.Clear();
            }

            var session = VaultStore.Load(_vaultPath, passUtf8);
            EnterUnlockedState(session, "Vault unlocked.");
        }
        catch (CryptographicException)
        {
            _unlockError.Text = _detectedVaultMode == UnlockMode.WindowsDpapi
                ? "Windows DPAPI decryption failed for this Windows user."
                : "Incorrect passphrase or corrupted vault.";
            _unlockPassInput.Focus();
        }
        catch (Exception ex)
        {
            _unlockError.Text = ex.Message;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passUtf8);
        }
    }

    private void EnterUnlockedState(VaultSession session, string status)
    {
        _session?.Dispose();
        _session = session;
        TouchActivity();
        _headerModeLabel.Text = $"Mode: {FormatMode(session.Mode)} · Auto-lock {session.Settings.AutoLockMinutes}m";
        SetFilter(null);
        RefreshPreflightIndicator();
        SetStatus(status);
        ShowPanel(_vaultPanel);
    }

    private void LockVault(string reason)
    {
        UnregisterRiotHotkey();
        CancelAutoLogin();
        CloseActiveModal();
        ClearClipboardNow(null);
        _session?.Dispose();
        _session = null;
        _accountList.Items.Clear();
        PrepareUnlockView(autoTryDpapi: false, message: reason);
    }

    private void CloseActiveModal()
    {
        if (_activeModal is { IsDisposed: false } modal)
        {
            try { modal.DialogResult = DialogResult.Cancel; modal.Close(); }
            catch { /* Already closing */ }
        }
        _activeModal = null;
    }

    private void SetFilter(AccountPlatform? filter)
    {
        TouchActivity();
        _platformFilter = filter;
        StyleFilterButton(_filterAllBtn, filter is null);
        StyleFilterButton(_filterBnetBtn, filter == AccountPlatform.BattleNet);
        StyleFilterButton(_filterRiotBtn, filter == AccountPlatform.Riot);
        RefreshAccountList();
    }

    private static void StyleFilterButton(Button btn, bool active)
    {
        btn.BackColor = active ? UiTheme.SurfaceAlt : UiTheme.Bg;
        btn.FlatAppearance.BorderColor = active ? UiTheme.Accent : UiTheme.Border;
        btn.ForeColor = active ? UiTheme.Text : UiTheme.TextMuted;
    }

    private void RefreshAccountList(string? selectId = null)
    {
        _accountList.BeginUpdate();
        _accountList.Items.Clear();
        if (_session is not null)
        {
            foreach (var acc in _session.Accounts)
            {
                if (_platformFilter is null || acc.Platform == _platformFilter.Value)
                    _accountList.Items.Add(acc);
            }
        }
        if (selectId is not null)
        {
            for (int i = 0; i < _accountList.Items.Count; i++)
            {
                if (_accountList.Items[i] is AccountRecord r && r.Id == selectId)
                {
                    _accountList.SelectedIndex = i;
                    break;
                }
            }
        }
        else if (_accountList.Items.Count > 0 && _accountList.SelectedIndex < 0)
        {
            _accountList.SelectedIndex = 0;
        }
        _accountList.EndUpdate();
        UpdateActionButtons();
    }

    private AccountRecord? SelectedAccount => _accountList.SelectedItem as AccountRecord;

    private void UpdateActionButtons()
    {
        var acc = SelectedAccount;
        bool has = acc is not null && !_switchInProgress;
        _switchBtn.Enabled = has;
        _copyLoginBtn.Enabled = has && !string.IsNullOrWhiteSpace(acc!.Login);
        _copyPassBtn.Enabled = has && acc!.HasPassword;
        _editBtn.Enabled = has;
        _deleteBtn.Enabled = has;
        SyncRiotHotkey();
    }

    private void SyncRiotHotkey()
    {
        bool shouldRegister =
            _session is not null &&
            !_switchInProgress &&
            SelectedAccount is { Platform: AccountPlatform.Riot, HasPassword: true } a &&
            !string.IsNullOrWhiteSpace(a.Login);

        if (shouldRegister && !_riotHotkeyRegistered && IsHandleCreated)
        {
            _riotHotkeyRegistered = RegisterHotKey(Handle, RiotFillHotkeyId, ModControl | ModAlt | ModNoRepeat, VkR);
        }
        else if (!shouldRegister && _riotHotkeyRegistered)
        {
            UnregisterRiotHotkey();
        }
    }

    private void UnregisterRiotHotkey()
    {
        if (!_riotHotkeyRegistered) return;
        if (IsHandleCreated) UnregisterHotKey(Handle, RiotFillHotkeyId);
        _riotHotkeyRegistered = false;
    }

    private async void TriggerRiotUiaFill()
    {
        if (_session is null || _switchInProgress || SelectedAccount is not { Platform: AccountPlatform.Riot } acc)
            return;

        TouchActivity();
        byte[] pwSnapshot = acc.PasswordUtf8.ToArray();
        string label = acc.Label;
        string login = acc.Login;
        _switchInProgress = true;
        UpdateActionButtons();
        SetStatus($"Filling Riot Sign In for {label} via UIA...");

        try
        {
            SwitchResult res = await Task.Run(() => RiotUiaLogin.FillForegroundRiotSignIn(label, login, pwSnapshot));
            SetStatus(res.Message, isWarning: !res.Ok);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pwSnapshot);
            _switchInProgress = false;
            UpdateActionButtons();
        }
    }

    private void AddAccount()
    {
        if (_session is not { } activeSession) return;
        TouchActivity();
        using var dlg = new AccountEditorDialog();
        _activeModal = dlg;
        DialogResult res;
        try { res = dlg.ShowDialog(this); }
        finally { if (ReferenceEquals(_activeModal, dlg)) _activeModal = null; }
        if (res != DialogResult.OK || !ReferenceEquals(_session, activeSession)) return;

        var acc = new AccountRecord
        {
            Platform = dlg.SelectedPlatform,
            Label = dlg.AccountLabel,
            Handle = dlg.AccountHandle,
            Login = dlg.AccountLogin,
            Notes = dlg.AccountNotes
        };

        byte[] pw = dlg.ExtractPasswordUtf8AndClear();
        try { acc.SetPasswordUtf8(pw); }
        finally { CryptographicOperations.ZeroMemory(pw); }

        _session.Accounts.Add(acc);
        SaveCurrentSession();
        RefreshAccountList(acc.Id);
        SetStatus($"Saved {acc.Label} to encrypted vault.");
    }

    private void EditSelectedAccount()
    {
        if (_session is not { } activeSession || SelectedAccount is not { } acc) return;
        TouchActivity();
        using var dlg = new AccountEditorDialog(acc);
        _activeModal = dlg;
        DialogResult res;
        try { res = dlg.ShowDialog(this); }
        finally { if (ReferenceEquals(_activeModal, dlg)) _activeModal = null; }
        if (res != DialogResult.OK || !ReferenceEquals(_session, activeSession)) return;

        acc.Platform = dlg.SelectedPlatform;
        acc.Label = dlg.AccountLabel;
        acc.Handle = dlg.AccountHandle;
        acc.Login = dlg.AccountLogin;
        acc.Notes = dlg.AccountNotes;

        if (dlg.PasswordChanged)
        {
            byte[] pw = dlg.ExtractPasswordUtf8AndClear();
            try { acc.SetPasswordUtf8(pw); }
            finally { CryptographicOperations.ZeroMemory(pw); }
        }

        SaveCurrentSession();
        RefreshAccountList(acc.Id);
        SetStatus($"Updated {acc.Label}.");
    }

    private void DeleteSelectedAccount()
    {
        if (_session is not { } activeSession || SelectedAccount is not { } acc) return;
        TouchActivity();
        var res = MessageBox.Show(
            this,
            $"Delete '{acc.Label}' ({acc.Handle}) from the local vault?",
            "Delete Account",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (res != DialogResult.Yes || !ReferenceEquals(_session, activeSession)) return;
        _session.Accounts.Remove(acc);
        acc.Dispose();
        SaveCurrentSession();
        RefreshAccountList();
        SetStatus("Account removed and zeroed.");
    }

    private async void RunSafeSwitch()
    {
        if (_session is null || _switchInProgress || SelectedAccount is not { } acc) return;
        TouchActivity();
        RefreshPreflightIndicator();

        bool runBnetAutoLogin =
            acc.Platform == AccountPlatform.BattleNet &&
            _session.Settings.AutoSubmitBattleNetLogin &&
            !string.IsNullOrWhiteSpace(acc.Login) &&
            acc.HasPassword;

        bool runRiotUia =
            acc.Platform == AccountPlatform.Riot &&
            !string.IsNullOrWhiteSpace(acc.Login) &&
            acc.HasPassword;

        byte[] pwSnapshot = (runBnetAutoLogin || runRiotUia) ? acc.PasswordUtf8.ToArray() : Array.Empty<byte>();
        string accLabel = acc.Label;
        string accLogin = acc.Login;
        var settings = _session.Settings;
        var activeSession = _session;

        _switchInProgress = true;
        _autoLoginCts?.Dispose();
        _autoLoginCts = new CancellationTokenSource();
        CancellationToken ct = _autoLoginCts.Token;

        UpdateActionButtons();
        _clearClipBtn.Text = "Cancel";
        _clearClipBtn.Visible = runBnetAutoLogin || runRiotUia;
        SetStatus($"Switching launcher for {accLabel}...");
        Cursor = Cursors.WaitCursor;

        try
        {
            SwitchResult result = await Task.Run(() => LauncherGuard.SafeSwitch(acc, settings), ct);
            RefreshPreflightIndicator();

            if (!ReferenceEquals(_session, activeSession))
            {
                CryptographicOperations.ZeroMemory(pwSnapshot);
                return;
            }

            if (!result.Ok)
            {
                CryptographicOperations.ZeroMemory(pwSnapshot);
                SetStatus(result.Message, isWarning: true);
                return;
            }

            if (runBnetAutoLogin)
            {
                Cursor = Cursors.Default;
                var preExistingLogs = result.PreExistingBattleNetLogs ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                SwitchResult loginRes = await Task.Run(
                    () => BattleNetAutoLogin.CompleteLoginAsync(
                        accLabel,
                        accLogin,
                        pwSnapshot,
                        _clipboard,
                        preExistingLogs,
                        hwnd => (bool)Invoke(() => BattleNetAutoLogin.BringWindowToFront(hwnd)),
                        msg => BeginInvoke(() =>
                        {
                            TouchActivity();
                            _statusText.ForeColor = UiTheme.WarnAmber;
                            _statusText.Text = msg;
                        }),
                        ct),
                    ct);

                SetStatus(loginRes.Message, isWarning: !loginRes.Ok);
            }
            else if (runRiotUia)
            {
                Cursor = Cursors.Default;
                SwitchResult riotRes = await Task.Run(
                    () => RiotUiaLogin.WaitFocusAndFillAsync(
                        accLabel,
                        accLogin,
                        pwSnapshot,
                        hwnd => (bool)Invoke(() => BattleNetAutoLogin.BringWindowToFront(hwnd)),
                        msg => BeginInvoke(() =>
                        {
                            TouchActivity();
                            _statusText.ForeColor = UiTheme.WarnAmber;
                            _statusText.Text = msg;
                        }),
                        ct),
                    ct);

                SetStatus(riotRes.Message, isWarning: !riotRes.Ok);
            }
            else if (!string.IsNullOrWhiteSpace(acc.Login))
            {
                // Never fall through to copying password if copying login fails
                if (_clipboard.CopySecretText(acc.Login))
                {
                    string nextHint = acc.HasPassword ? "Paste Login (Ctrl+V) · then Copy Pass" : "Paste Login (Ctrl+V)";
                    StartClipboardCountdown($"{result.Message} · {nextHint}");
                }
                else
                {
                    SetStatus($"{result.Message} · Clipboard busy — click Copy Login.", isWarning: true);
                }
            }
            else
            {
                SetStatus(result.Message);
            }
        }
        catch (OperationCanceledException)
        {
            CryptographicOperations.ZeroMemory(pwSnapshot);
            _clipboard.ClearIfOwned();
            SetStatus("Battle.net auto-login cancelled.", isWarning: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pwSnapshot);
            _switchInProgress = false;
            Cursor = Cursors.Default;
            _clearClipBtn.Text = "Clear Now";
            _clearClipBtn.Visible = _clipboardExpiresUtc.HasValue;
            UpdateActionButtons();
        }
    }

    private void CancelAutoLogin()
    {
        try { _autoLoginCts?.Cancel(); }
        catch { /* Already disposed */ }
    }

    private void CopySelectedLogin()
    {
        if (_session is null || SelectedAccount is not { } acc || string.IsNullOrWhiteSpace(acc.Login)) return;
        TouchActivity();
        if (_clipboard.CopySecretText(acc.Login))
            StartClipboardCountdown($"Login ({acc.Label})");
        else
            SetStatus("Could not open Windows clipboard.", isWarning: true);
    }

    private void CopySelectedPassword()
    {
        if (_session is null || SelectedAccount is not { } acc || !acc.HasPassword) return;
        TouchActivity();
        if (_clipboard.CopySecretUtf8(acc.PasswordUtf8))
            StartClipboardCountdown($"Password ({acc.Label})");
        else
            SetStatus("Could not open Windows clipboard.", isWarning: true);
    }

    private void OpenSettings()
    {
        if (_session is not { } activeSession) return;
        TouchActivity();
        using var dlg = new SettingsDialog(activeSession, _vaultPath);
        _activeModal = dlg;
        DialogResult res;
        try { res = dlg.ShowDialog(this); }
        finally { if (ReferenceEquals(_activeModal, dlg)) _activeModal = null; }
        if (res != DialogResult.OK || !ReferenceEquals(_session, activeSession)) return;

        byte[] newPass = dlg.ExtractNewPassphraseUtf8AndClear();
        try
        {
            _session.Mode = dlg.ChosenMode;
            if (dlg.ChosenMode == UnlockMode.WindowsDpapi)
            {
                _session.SetSessionPassphrase(ReadOnlySpan<byte>.Empty);
            }
            else if (newPass.Length > 0)
            {
                _session.SetSessionPassphrase(newPass);
            }

            _session.Settings.AutoLockMinutes = dlg.AutoLockMinutes;
            _session.Settings.ClipboardClearSeconds = dlg.ClipboardClearSeconds;
            _session.Settings.PrefillBattleNetEmail = dlg.PrefillBattleNetEmail;
            _session.Settings.AutoSubmitBattleNetLogin = dlg.AutoSubmitBattleNetLogin;
            _session.Settings.LockOnMinimize = dlg.LockOnMinimize;
            _session.Settings.CustomBattleNetPath = dlg.CustomBattleNetPath;
            _session.Settings.CustomRiotClientPath = dlg.CustomRiotClientPath;

            SaveCurrentSession();
            _headerModeLabel.Text = $"Mode: {FormatMode(_session.Mode)} · Auto-lock {_session.Settings.AutoLockMinutes}m";
            SetStatus("Settings saved and vault re-encrypted.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(newPass);
        }
    }

    private void SaveCurrentSession()
    {
        if (_session is null) return;
        VaultStore.Save(_vaultPath, _session);
    }

    private void StartClipboardCountdown(string label)
    {
        int seconds = _session?.Settings.ClipboardClearSeconds ?? 12;
        _clipboardLabel = label;
        _clipboardExpiresUtc = DateTime.UtcNow.AddSeconds(seconds);
        _clearClipBtn.Visible = true;
        UpdateClipboardStatus();
    }

    private void ClearClipboardNow(string? statusMessage)
    {
        bool hadOwned = _clipboard.HasActiveSecret;
        bool cleared = _clipboard.ClearIfOwned();
        if (hadOwned && !cleared && _clipboard.HasActiveSecret)
        {
            SetStatus("Clipboard busy — click Clear Now to retry.", isWarning: true);
            return;
        }
        _clipboardExpiresUtc = null;
        _clipboardLabel = string.Empty;
        _clearClipBtn.Visible = false;
        if (statusMessage is not null) SetStatus(statusMessage);
    }

    private void OnUiTick()
    {
        if (_clipboardExpiresUtc.HasValue)
        {
            if (!_clipboard.HasActiveSecret)
            {
                _clipboardExpiresUtc = null;
                _clearClipBtn.Visible = false;
                SetStatus("Clipboard replaced externally · tracking stopped.");
            }
            else if (DateTime.UtcNow >= _clipboardExpiresUtc.Value)
            {
                ClearClipboardNow("Clipboard auto-wiped.");
            }
            else
            {
                UpdateClipboardStatus();
            }
        }

        if (_session is not null)
        {
            int lockMin = Math.Clamp(_session.Settings.AutoLockMinutes, 1, 60);
            if ((DateTime.UtcNow - _lastActivityUtc).TotalMinutes >= lockMin)
            {
                LockVault($"Auto-locked after {lockMin}m idle.");
            }
        }
    }

    private void UpdateClipboardStatus()
    {
        if (!_clipboardExpiresUtc.HasValue) return;
        int remain = Math.Max(1, (int)Math.Ceiling((_clipboardExpiresUtc.Value - DateTime.UtcNow).TotalSeconds));
        _statusText.ForeColor = UiTheme.WarnAmber;
        _statusText.Text = $"{_clipboardLabel} copied (hidden from Win+V) · auto-wipes in {remain}s";
    }

    private void RefreshPreflightIndicator()
    {
        string? game = LauncherGuard.FindActiveGameProcess();
        if (game is null)
        {
            _preflightLabel.Text = "● Safe · Offline";
            _preflightLabel.ForeColor = UiTheme.SafeGreen;
        }
        else
        {
            _preflightLabel.Text = $"● Game Active: {game}";
            _preflightLabel.ForeColor = UiTheme.WarnAmber;
        }
    }

    private void SetStatus(string text, bool isWarning = false)
    {
        if (_clipboardExpiresUtc.HasValue && !isWarning) return;
        _statusText.ForeColor = isWarning ? UiTheme.AccentHover : UiTheme.TextMuted;
        _statusText.Text = text;
    }

    private void DrawAccountRow(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _accountList.Items.Count) return;
        if (_accountList.Items[e.Index] is not AccountRecord acc) return;

        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var bgBrush = new SolidBrush(selected ? UiTheme.SurfaceAlt : UiTheme.Surface);
        e.Graphics.FillRectangle(bgBrush, e.Bounds);

        if (selected)
        {
            using var accentBrush = new SolidBrush(UiTheme.Accent);
            e.Graphics.FillRectangle(accentBrush, e.Bounds.X, e.Bounds.Y + 4, 3, e.Bounds.Height - 8);
        }

        // Bottom subtle divider
        using var divPen = new Pen(UiTheme.Border);
        e.Graphics.DrawLine(divPen, e.Bounds.X + 12, e.Bounds.Bottom - 1, e.Bounds.Right - 12, e.Bounds.Bottom - 1);

        // Platform badge
        bool isBnet = acc.Platform == AccountPlatform.BattleNet;
        var badgeRect = new Rectangle(e.Bounds.X + 14, e.Bounds.Y + 18, 48, 22);
        using (var badgeBrush = new SolidBrush(isBnet ? UiTheme.BnetBadge : UiTheme.RiotBadge))
            e.Graphics.FillRectangle(badgeBrush, badgeRect);
        TextRenderer.DrawText(e.Graphics, isBnet ? "BNET" : "RIOT", UiTheme.SmallFont, badgeRect, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        // Primary line: Label + Handle
        int textX = e.Bounds.X + 76;
        TextRenderer.DrawText(e.Graphics, acc.Label, UiTheme.HeadingFont, new Point(textX, e.Bounds.Y + 10), UiTheme.Text);

        if (!string.IsNullOrWhiteSpace(acc.Handle))
        {
            Size labelSize = TextRenderer.MeasureText(acc.Label, UiTheme.HeadingFont);
            TextRenderer.DrawText(e.Graphics, acc.Handle, UiTheme.MonoFont, new Point(textX + labelSize.Width + 6, e.Bounds.Y + 12), UiTheme.TextMuted);
        }

        // Secondary line: Masked login + notes
        string sub = acc.MaskedLogin();
        if (!string.IsNullOrWhiteSpace(acc.Notes)) sub += $"  ·  {acc.Notes}";
        if (!acc.HasPassword) sub += "  ·  (no password saved)";
        TextRenderer.DrawText(e.Graphics, sub, UiTheme.SmallFont, new Point(textX, e.Bounds.Y + 34), UiTheme.TextMuted);
    }

    private void OnGlobalKeyDown(object? sender, KeyEventArgs e)
    {
        TouchActivity();
        if (_session is null) return;

        if (e.Control && e.KeyCode == Keys.L)
        {
            e.SuppressKeyPress = true;
            LockVault("Vault locked (Ctrl+L).");
        }
        else if (e.Control && e.KeyCode == Keys.N)
        {
            e.SuppressKeyPress = true;
            AddAccount();
        }
        else if (e.Control && e.KeyCode == Keys.D1)
        {
            e.SuppressKeyPress = true;
            CopySelectedLogin();
        }
        else if (e.Control && e.KeyCode == Keys.D2)
        {
            e.SuppressKeyPress = true;
            CopySelectedPassword();
        }
        else if (e.KeyCode == Keys.Escape && _switchInProgress)
        {
            e.SuppressKeyPress = true;
            CancelAutoLogin();
        }
        else if (e.KeyCode == Keys.Escape && _clipboardExpiresUtc.HasValue)
        {
            e.SuppressKeyPress = true;
            ClearClipboardNow("Clipboard cleared (Esc).");
        }
    }

    private void ShowPanel(Panel target)
    {
        _setupPanel.Visible = target == _setupPanel;
        _unlockPanel.Visible = target == _unlockPanel;
        _vaultPanel.Visible = target == _vaultPanel;
        if (target == _setupPanel && _setupPanel.Controls.Count > 0) CenterControl(_setupPanel.Controls[0], _setupPanel);
        if (target == _unlockPanel && _unlockPanel.Controls.Count > 0) CenterControl(_unlockPanel.Controls[0], _unlockPanel);
    }

    private static void CenterControl(Control child, Control parent)
    {
        child.Location = new Point(
            Math.Max(12, (parent.ClientSize.Width - child.Width) / 2),
            Math.Max(12, (parent.ClientSize.Height - child.Height) / 2));
    }

    private static void DrawCardBorder(object? sender, PaintEventArgs e)
    {
        if (sender is not Control c) return;
        using var pen = new Pen(UiTheme.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
    }

    private static string FormatMode(UnlockMode mode) => mode switch
    {
        UnlockMode.MasterPassphrase => "Master Passphrase",
        UnlockMode.WindowsDpapi => "Windows DPAPI",
        UnlockMode.PassphraseAndDpapi => "Passphrase + DPAPI",
        _ => "Unknown"
    };

    private void TouchActivity() => _lastActivityUtc = DateTime.UtcNow;
}
