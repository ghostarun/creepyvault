using System.Security.Cryptography;
using System.Text;

namespace CreepyVault;

internal sealed class MainForm : Form
{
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

    private Panel _setupPanel = null!;
    private Panel _unlockPanel = null!;
    private Panel _vaultPanel = null!;

    // Setup controls
    private RadioButton _setupBoth = null!;
    private RadioButton _setupPin = null!;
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
    private StatusPillLabel _preflightPill = null!;
    private ListBox _accountList = null!;
    private TextBox _searchBox = null!;
    private PillButton _filterAllBtn = null!;
    private PillButton _filterBnetBtn = null!;
    private PillButton _filterRiotBtn = null!;
    private PillButton _switchBtn = null!;
    private PillButton _copyLoginBtn = null!;
    private PillButton _copyPassBtn = null!;
    private PillButton _editBtn = null!;
    private PillButton _deleteBtn = null!;
    private Panel _statusStrip = null!;
    private Label _statusText = null!;
    private PillButton _clearClipBtn = null!;

    public MainForm()
    {
        Text = "CreepyVault";
        MinimumSize = new Size(740, 540);
        Size = new Size(800, 580);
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
        CancelAutoLogin();
        _uiTimer.Stop();
        _clipboard.ClearIfOwned();
        _session?.Dispose();
        _session = null;
        base.OnFormClosing(e);
    }

    private void BuildSetupPanel()
    {
        _setupPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Bg, Visible = false };
        var card = new RoundedCardPanel
        {
            Size = new Size(510, 426),
            CornerRadius = 16,
            FillColor = UiTheme.Surface,
            BorderColor = UiTheme.Border
        };

        var title = UiTheme.MakeLabel("CreepyVault", font: UiTheme.TitleFont);
        title.Location = new Point(26, 22);
        var sub = UiTheme.MakeLabel("100% offline alt vault for CreepyWatch · zero network · AES-256-GCM", muted: true, font: UiTheme.SmallFont);
        sub.Location = new Point(26, 50);

        var modeHdr = UiTheme.MakeLabel("Choose Unlock Mode", muted: true, font: UiTheme.SmallFont);
        modeHdr.Location = new Point(26, 82);

        _setupBoth = new RadioButton { Text = "Master Passphrase + Windows DPAPI (Double-Locked)", Location = new Point(26, 104), AutoSize = true, Checked = true, ForeColor = UiTheme.Text };
        _setupPin = new RadioButton { Text = "PIN + Windows DPAPI (4–12 digits · Quick Unlock)", Location = new Point(26, 130), AutoSize = true, ForeColor = UiTheme.Text };
        _setupPass = new RadioButton { Text = "Master Passphrase Only (PBKDF2-SHA256 + AES-256-GCM)", Location = new Point(26, 156), AutoSize = true, ForeColor = UiTheme.Text };
        _setupDpapi = new RadioButton { Text = "Windows DPAPI Only (Zero-Password · Instant Open)", Location = new Point(26, 182), AutoSize = true, ForeColor = UiTheme.Text };

        _setupPassInput = UiTheme.MakeTextBox(password: true, placeholder: "Master passphrase (min 8 characters)");
        _setupPassInput.SetBounds(26, 220, 444, 28);
        _setupConfirmInput = UiTheme.MakeTextBox(password: true, placeholder: "Confirm master passphrase");
        _setupConfirmInput.SetBounds(26, 258, 444, 28);

        EventHandler togglePass = (_, _) =>
        {
            bool needsSecret = !_setupDpapi.Checked;
            bool isPin = _setupPin.Checked;
            _setupPassInput.Enabled = needsSecret;
            _setupConfirmInput.Enabled = needsSecret;
            _setupPassInput.MaxLength = isPin ? 12 : 256;
            _setupConfirmInput.MaxLength = isPin ? 12 : 256;
            _setupPassInput.PlaceholderText = isPin ? "PIN (4–12 digits)" : "Master passphrase (min 8 characters)";
            _setupConfirmInput.PlaceholderText = isPin ? "Confirm PIN (4–12 digits)" : "Confirm master passphrase";
            if (!needsSecret || isPin) { _setupPassInput.Clear(); _setupConfirmInput.Clear(); }
        };
        _setupBoth.CheckedChanged += togglePass;
        _setupPin.CheckedChanged += togglePass;
        _setupPass.CheckedChanged += togglePass;
        _setupDpapi.CheckedChanged += togglePass;

        _setupError = UiTheme.MakeLabel("", font: UiTheme.SmallFont);
        _setupError.ForeColor = UiTheme.AccentHover;
        _setupError.Location = new Point(26, 294);

        var createBtn = UiTheme.MakeButton("Create Encrypted Vault", primary: true, width: 444, height: 36);
        createBtn.Location = new Point(26, 324);
        createBtn.Click += (_, _) => CreateVaultFromSetup();

        var foot = UiTheme.MakeLabel("Stored locally at %LOCALAPPDATA%\\CreepyVault\\vault.bin", muted: true, font: UiTheme.SmallFont);
        foot.Location = new Point(26, 374);

        card.Controls.AddRange([title, sub, modeHdr, _setupBoth, _setupPin, _setupPass, _setupDpapi, _setupPassInput, _setupConfirmInput, _setupError, createBtn, foot]);
        _setupPanel.Controls.Add(card);
        _setupPanel.Resize += (_, _) => CenterControl(card, _setupPanel);
        Controls.Add(_setupPanel);
    }

    private void BuildUnlockPanel()
    {
        _unlockPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Bg, Visible = false };
        var card = new RoundedCardPanel
        {
            Size = new Size(440, 260),
            CornerRadius = 16,
            FillColor = UiTheme.Surface,
            BorderColor = UiTheme.Border
        };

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

        // Top Seamless Header Bar
        var header = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = UiTheme.Bg, Padding = new Padding(20, 12, 20, 8) };
        var title = UiTheme.MakeLabel("CreepyVault", font: UiTheme.TitleFont);
        title.Location = new Point(20, 10);
        _headerModeLabel = UiTheme.MakeLabel("", muted: true, font: UiTheme.SmallFont);
        _headerModeLabel.Location = new Point(21, 38);

        var rightHeader = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 6, 0, 0)
        };
        _preflightPill = new StatusPillLabel { Margin = new Padding(0, 4, 12, 0) };
        _preflightPill.UpdatePill("● Safe · Offline", UiTheme.SafeGreen, UiTheme.SafeGreenBg);

        var settingsBtn = UiTheme.MakeButton("Settings", width: 84, height: 32, radius: 8);
        settingsBtn.Margin = new Padding(0, 1, 8, 0);
        settingsBtn.Click += (_, _) => OpenSettings();

        var lockBtn = UiTheme.MakeButton("Lock", width: 70, height: 32, radius: 8);
        lockBtn.Margin = new Padding(0, 1, 0, 0);
        lockBtn.Click += (_, _) => LockVault("Vault locked.");

        rightHeader.Controls.AddRange([_preflightPill, settingsBtn, lockBtn]);
        header.Controls.AddRange([title, _headerModeLabel, rightHeader]);

        // Segmented Filter + Search + Add Bar
        var toolbar = new Panel { Dock = DockStyle.Top, Width = 780, Height = 50, BackColor = UiTheme.Bg, Padding = new Padding(20, 8, 20, 8) };
        _filterAllBtn = UiTheme.MakeButton("All", width: 74, height: 30, radius: 15);
        _filterAllBtn.Location = new Point(20, 10);
        _filterAllBtn.Click += (_, _) => SetFilter(null);

        _filterBnetBtn = UiTheme.MakeButton("Battle.net", width: 102, height: 30, radius: 15);
        _filterBnetBtn.Location = new Point(100, 10);
        _filterBnetBtn.Click += (_, _) => SetFilter(AccountPlatform.BattleNet);

        _filterRiotBtn = UiTheme.MakeButton("Riot", width: 78, height: 30, radius: 15);
        _filterRiotBtn.Location = new Point(208, 10);
        _filterRiotBtn.Click += (_, _) => SetFilter(AccountPlatform.Riot);

        _searchBox = UiTheme.MakeTextBox(placeholder: "Search accounts... (Ctrl+F)");
        _searchBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _searchBox.SetBounds(298, 12, toolbar.Width - 452, 26);
        _searchBox.TextChanged += (_, _) => { TouchActivity(); RefreshAccountList(SelectedAccount?.Id); };

        var addBtn = UiTheme.MakeButton("+ Add Account", primary: true, width: 126, height: 30, radius: 8);
        addBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        addBtn.Location = new Point(toolbar.Width - 146, 10);
        addBtn.Click += (_, _) => AddAccount();
        toolbar.Controls.AddRange([_filterAllBtn, _filterBnetBtn, _filterRiotBtn, _searchBox, addBtn]);

        // Bottom Status & Clipboard Bar
        _statusStrip = new Panel { Dock = DockStyle.Bottom, Width = 780, Height = 38, BackColor = UiTheme.Surface, Padding = new Padding(20, 6, 20, 6) };
        _statusText = UiTheme.MakeLabel("Ready · Offline", muted: true, font: UiTheme.SmallFont);
        _statusText.Location = new Point(20, 11);
        _clearClipBtn = UiTheme.MakeButton("Clear Now", width: 84, height: 24, radius: 6);
        _clearClipBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _clearClipBtn.Location = new Point(_statusStrip.Width - 104, 7);
        _clearClipBtn.Visible = false;
        _clearClipBtn.Click += (_, _) =>
        {
            if (_switchInProgress)
            {
                CancelAutoLogin();
                SetStatus("Auto-login cancelled.", isWarning: true);
            }
            else
            {
                ClearClipboardNow("Clipboard cleared.");
            }
        };
        _statusStrip.Controls.AddRange([_statusText, _clearClipBtn]);

        // Floating Action Bar for Selected Account
        var actionBar = new Panel { Dock = DockStyle.Bottom, Height = 58, BackColor = UiTheme.Bg, Padding = new Padding(20, 10, 20, 10) };
        var actionFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent
        };
        _switchBtn = UiTheme.MakeButton("Safe Switch", primary: true, width: 124, height: 36, radius: 9);
        _switchBtn.Margin = new Padding(0, 0, 10, 0);
        _switchBtn.Click += (_, _) => RunSafeSwitch();

        _copyLoginBtn = UiTheme.MakeButton("Copy Login", width: 102, height: 36, radius: 9);
        _copyLoginBtn.Margin = new Padding(0, 0, 8, 0);
        _copyLoginBtn.Click += (_, _) => CopySelectedLogin();

        _copyPassBtn = UiTheme.MakeButton("Copy Pass", width: 100, height: 36, radius: 9);
        _copyPassBtn.Margin = new Padding(0, 0, 18, 0);
        _copyPassBtn.Click += (_, _) => CopySelectedPassword();

        _editBtn = UiTheme.MakeButton("Edit", width: 72, height: 36, radius: 9);
        _editBtn.Margin = new Padding(0, 0, 8, 0);
        _editBtn.Click += (_, _) => EditSelectedAccount();

        _deleteBtn = UiTheme.MakeButton("Delete", width: 76, height: 36, radius: 9);
        _deleteBtn.Click += (_, _) => DeleteSelectedAccount();

        actionFlow.Controls.AddRange([_switchBtn, _copyLoginBtn, _copyPassBtn, _editBtn, _deleteBtn]);
        actionBar.Controls.Add(actionFlow);

        // Floating Account Cards Container
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 4), BackColor = UiTheme.Bg };
        _accountList = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.Bg,
            ForeColor = UiTheme.Text,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 76,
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
            : _setupPin.Checked
                ? UnlockMode.PinAndDpapi
                : _setupPass.Checked ? UnlockMode.MasterPassphrase : UnlockMode.WindowsDpapi;

        byte[] passUtf8 = Array.Empty<byte>();
        try
        {
            if (mode == UnlockMode.PinAndDpapi)
            {
                if (!VaultStore.IsValidPin(_setupPassInput.Text))
                {
                    _setupError.Text = "PIN must be 4–12 digits (numbers 0–9 only).";
                    return;
                }
                if (_setupPassInput.Text != _setupConfirmInput.Text)
                {
                    _setupError.Text = "PINs do not match.";
                    return;
                }
                passUtf8 = Encoding.UTF8.GetBytes(_setupPassInput.Text);
            }
            else if (mode != UnlockMode.WindowsDpapi)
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
        bool isPin = _detectedVaultMode == UnlockMode.PinAndDpapi;
        _unlockPassInput.Visible = needsPass;
        _unlockPassInput.MaxLength = isPin ? 12 : 256;
        _unlockPassInput.PlaceholderText = isPin ? "Enter PIN (4–12 digits)" : "Enter master passphrase";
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
            if (_detectedVaultMode == UnlockMode.PinAndDpapi) Thread.Sleep(500);
            _unlockError.Text = _detectedVaultMode == UnlockMode.WindowsDpapi
                ? "Windows DPAPI decryption failed for this Windows user."
                : _detectedVaultMode == UnlockMode.PinAndDpapi
                    ? "Incorrect PIN or corrupted vault."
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

    private static void StyleFilterButton(PillButton btn, bool active)
    {
        btn.IsActiveChip = active;
        btn.Invalidate();
    }

    private void RefreshAccountList(string? selectId = null)
    {
        int total = _session?.Accounts.Count ?? 0;
        int bnetCount = _session?.Accounts.Count(a => a.Platform == AccountPlatform.BattleNet) ?? 0;
        int riotCount = _session?.Accounts.Count(a => a.Platform == AccountPlatform.Riot) ?? 0;
        _filterAllBtn.Text = $"All ({total})";
        _filterBnetBtn.Text = $"Battle.net ({bnetCount})";
        _filterRiotBtn.Text = $"Riot ({riotCount})";

        string query = _searchBox?.Text.Trim() ?? string.Empty;

        _accountList.BeginUpdate();
        _accountList.Items.Clear();
        if (_session is not null)
        {
            foreach (var acc in _session.Accounts)
            {
                if (_platformFilter is not null && acc.Platform != _platformFilter.Value) continue;
                if (!string.IsNullOrEmpty(query) &&
                    !acc.Label.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !acc.Handle.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !acc.Notes.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;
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
            SetStatus("Launcher auto-login cancelled.", isWarning: true);
        }
        catch (Exception ex)
        {
            CryptographicOperations.ZeroMemory(pwSnapshot);
            _clipboard.ClearIfOwned();
            SetStatus($"Switch error: {ex.Message}", isWarning: true);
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
            RefreshAccountList();
            _headerModeLabel.Text = $"Mode: {FormatMode(_session.Mode)} · Auto-lock {_session.Settings.AutoLockMinutes}m";
            SetStatus(dlg.ImportedAccounts ? "Imported backup accounts and saved vault." : "Settings saved and vault re-encrypted.");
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
            _preflightPill.UpdatePill("● Safe · Offline", UiTheme.SafeGreen, UiTheme.SafeGreenBg);
        else
            _preflightPill.UpdatePill($"● Active: {game}", UiTheme.WarnAmber, UiTheme.WarnAmberBg);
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

        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var outerBg = new SolidBrush(UiTheme.Bg))
            g.FillRectangle(outerBg, e.Bounds);

        bool selected = (e.State & DrawItemState.Selected) != 0;
        var cardRect = new RectangleF(e.Bounds.X + 4, e.Bounds.Y + 4, e.Bounds.Width - 10, e.Bounds.Height - 8);
        using var cardPath = UiTheme.CreateRoundedRect(cardRect, 10f);

        using (var cardBrush = new SolidBrush(selected ? UiTheme.SurfaceElevated : UiTheme.Surface))
            g.FillPath(cardBrush, cardPath);
        using (var borderPen = new Pen(selected ? UiTheme.BorderStrong : UiTheme.Border, 1f))
            g.DrawPath(borderPen, cardPath);

        if (selected)
        {
            using var accentBrush = new SolidBrush(UiTheme.Accent);
            using var railPath = UiTheme.CreateRoundedRect(new RectangleF(cardRect.X + 3, cardRect.Y + 12, 3.5f, cardRect.Height - 24), 2f);
            g.FillPath(accentBrush, railPath);
        }

        // Rounded Platform Pill Badge
        bool isBnet = acc.Platform == AccountPlatform.BattleNet;
        var badgeRect = new RectangleF(cardRect.X + 16, cardRect.Y + 21, 52, 24);
        using (var bp = UiTheme.CreateRoundedRect(badgeRect, 6f))
        {
            using var bb = new SolidBrush(isBnet ? UiTheme.BnetBadgeBg : UiTheme.RiotBadgeBg);
            g.FillPath(bb, bp);
            using var bpen = new Pen(isBnet ? UiTheme.BnetBadge : UiTheme.RiotBadge, 1f);
            g.DrawPath(bpen, bp);
        }
        TextRenderer.DrawText(g, isBnet ? "BNET" : "RIOT", UiTheme.BadgeFont, Rectangle.Round(badgeRect),
            isBnet ? Color.FromArgb(120, 190, 255) : Color.FromArgb(255, 130, 130),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        // Primary line: Label + Handle
        int textX = (int)cardRect.X + 82;
        TextRenderer.DrawText(g, acc.Label, UiTheme.HeadingFont, new Point(textX, (int)cardRect.Y + 12), UiTheme.Text);

        if (!string.IsNullOrWhiteSpace(acc.Handle))
        {
            Size labelSize = TextRenderer.MeasureText(acc.Label, UiTheme.HeadingFont);
            TextRenderer.DrawText(g, acc.Handle, UiTheme.MonoFont, new Point(textX + labelSize.Width + 8, (int)cardRect.Y + 14), UiTheme.TextMuted);
        }

        // Secondary line: Masked login + notes
        string sub = acc.MaskedLogin();
        if (!string.IsNullOrWhiteSpace(acc.Notes)) sub += $"  ·  {acc.Notes}";
        TextRenderer.DrawText(g, sub, UiTheme.SmallFont, new Point(textX, (int)cardRect.Y + 38), UiTheme.TextMuted);

        // Right-aligned status chip
        string chipText = acc.HasPassword ? "Ready" : "No Pass";
        var chipRect = new RectangleF(cardRect.Right - 72, cardRect.Y + 22, 58, 22);
        using (var cp = UiTheme.CreateRoundedRect(chipRect, 11f))
        {
            using var cb = new SolidBrush(acc.HasPassword ? UiTheme.SafeGreenBg : UiTheme.WarnAmberBg);
            g.FillPath(cb, cp);
        }
        TextRenderer.DrawText(g, chipText, UiTheme.SmallFont, Rectangle.Round(chipRect),
            acc.HasPassword ? UiTheme.SafeGreen : UiTheme.WarnAmber,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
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
        else if (e.Control && e.KeyCode == Keys.F)
        {
            e.SuppressKeyPress = true;
            _searchBox.Focus();
            _searchBox.SelectAll();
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
        UnlockMode.PinAndDpapi => "PIN + DPAPI",
        _ => "Unknown"
    };

    private void TouchActivity() => _lastActivityUtc = DateTime.UtcNow;
}
