using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CreepyVault;

internal static class UiTheme
{
    public static readonly Color Bg = Color.FromArgb(17, 18, 20);
    public static readonly Color Surface = Color.FromArgb(24, 26, 31);
    public static readonly Color SurfaceAlt = Color.FromArgb(32, 35, 42);
    public static readonly Color InputBg = Color.FromArgb(20, 22, 27);
    public static readonly Color Border = Color.FromArgb(46, 50, 60);
    public static readonly Color Text = Color.FromArgb(234, 236, 239);
    public static readonly Color TextMuted = Color.FromArgb(142, 149, 162);
    public static readonly Color Accent = Color.FromArgb(201, 74, 74);
    public static readonly Color AccentHover = Color.FromArgb(220, 88, 88);
    public static readonly Color SafeGreen = Color.FromArgb(63, 185, 120);
    public static readonly Color WarnAmber = Color.FromArgb(217, 160, 54);
    public static readonly Color BnetBadge = Color.FromArgb(52, 118, 176);
    public static readonly Color RiotBadge = Color.FromArgb(184, 62, 62);

    public static readonly Font TitleFont = new("Segoe UI", 14f, FontStyle.Bold);
    public static readonly Font HeadingFont = new("Segoe UI", 10.5f, FontStyle.Bold);
    public static readonly Font BodyFont = new("Segoe UI", 9.5f, FontStyle.Regular);
    public static readonly Font SmallFont = new("Segoe UI", 8.5f, FontStyle.Regular);
    public static readonly Font MonoFont = new("Consolas", 9f, FontStyle.Regular);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyDarkTitleBar(Form form)
    {
        try
        {
            int useDark = 1;
            DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int));
        }
        catch { /* Fallback gracefully on older builds */ }
    }

    public static void ApplyAppIcon(Form form)
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                form.Icon = Icon.ExtractAssociatedIcon(exe);
            }
        }
        catch { /* Fallback to default icon */ }
    }

    public static Button MakeButton(string text, bool primary = false, int width = 100, int height = 32)
    {
        var btn = new Button
        {
            Text = text,
            Width = width,
            Height = height,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, primary ? FontStyle.Bold : FontStyle.Regular),
            BackColor = primary ? Accent : SurfaceAlt,
            ForeColor = Text,
            Cursor = Cursors.Hand,
            TabStop = true
        };
        btn.FlatAppearance.BorderColor = primary ? Accent : Border;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = primary ? AccentHover : Color.FromArgb(44, 48, 58);
        btn.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(175, 60, 60) : Color.FromArgb(54, 58, 70);
        return btn;
    }

    public static TextBox MakeTextBox(bool password = false, string placeholder = "")
    {
        return new TextBox
        {
            BackColor = InputBg,
            ForeColor = Text,
            BorderStyle = BorderStyle.FixedSingle,
            Font = BodyFont,
            UseSystemPasswordChar = password,
            PlaceholderText = placeholder
        };
    }

    public static Label MakeLabel(string text, bool muted = false, Font? font = null)
    {
        return new Label
        {
            Text = text,
            ForeColor = muted ? TextMuted : Text,
            Font = font ?? BodyFont,
            AutoSize = true
        };
    }
}

internal sealed class AccountEditorDialog : Form
{
    private readonly ComboBox _platform;
    private readonly TextBox _label;
    private readonly TextBox _handle;
    private readonly TextBox _login;
    private readonly TextBox _password;
    private readonly TextBox _notes;
    private readonly bool _isEdit;

    public AccountPlatform SelectedPlatform => _platform.SelectedIndex == 1 ? AccountPlatform.Riot : AccountPlatform.BattleNet;
    public string AccountLabel => _label.Text.Trim();
    public string AccountHandle => _handle.Text.Trim();
    public string AccountLogin => _login.Text.Trim();
    public string AccountNotes => _notes.Text.Trim();
    public bool PasswordChanged => !string.IsNullOrEmpty(_password.Text);

    public byte[] ExtractPasswordUtf8AndClear()
    {
        string raw = _password.Text;
        _password.Clear();
        return string.IsNullOrEmpty(raw) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(raw);
    }

    public AccountEditorDialog(AccountRecord? existing = null)
    {
        _isEdit = existing is not null;
        Text = _isEdit ? "Edit Account — CreepyVault" : "Add Account — CreepyVault";
        ClientSize = new Size(422, 412);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = UiTheme.Bg;
        ForeColor = UiTheme.Text;
        Font = UiTheme.BodyFont;

        int y = 18;
        Controls.Add(Pos(UiTheme.MakeLabel("Platform", muted: true), 20, y));
        _platform = new ComboBox
        {
            Location = new Point(20, y + 20),
            Width = 382,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = UiTheme.InputBg,
            ForeColor = UiTheme.Text,
            FlatStyle = FlatStyle.Flat
        };
        _platform.Items.AddRange(["Battle.net (Overwatch)", "Riot Client (Valorant / LoL)"]);
        _platform.SelectedIndex = existing?.Platform == AccountPlatform.Riot ? 1 : 0;
        Controls.Add(_platform);

        y += 56;
        Controls.Add(Pos(UiTheme.MakeLabel("Label (e.g. Main, Tank Alt, Valo Smurf)", muted: true), 20, y));
        _label = UiTheme.MakeTextBox(placeholder: "Main");
        _label.SetBounds(20, y + 20, 382, 26);
        _label.Text = existing?.Label ?? string.Empty;
        Controls.Add(_label);

        y += 56;
        Controls.Add(Pos(UiTheme.MakeLabel("BattleTag / Riot ID (optional)", muted: true), 20, y));
        _handle = UiTheme.MakeTextBox(placeholder: "ghostarun#1234");
        _handle.SetBounds(20, y + 20, 382, 26);
        _handle.Text = existing?.Handle ?? string.Empty;
        Controls.Add(_handle);

        y += 56;
        Controls.Add(Pos(UiTheme.MakeLabel("Login Email / Username", muted: true), 20, y));
        _login = UiTheme.MakeTextBox(placeholder: "email@example.com or riot_username");
        _login.SetBounds(20, y + 20, 382, 26);
        _login.Text = existing?.Login ?? string.Empty;
        Controls.Add(_login);

        y += 56;
        string pwPrompt = _isEdit ? "Password (leave blank to keep saved)" : "Password (encrypted in vault)";
        Controls.Add(Pos(UiTheme.MakeLabel(pwPrompt, muted: true), 20, y));
        _password = UiTheme.MakeTextBox(password: true, placeholder: _isEdit ? "•••••••• (unchanged)" : "Enter password");
        _password.SetBounds(20, y + 20, 316, 26);
        Controls.Add(_password);

        var showBtn = UiTheme.MakeButton("Show", width: 60, height: 26);
        showBtn.Location = new Point(342, y + 20);
        showBtn.Click += (_, _) =>
        {
            _password.UseSystemPasswordChar = !_password.UseSystemPasswordChar;
            showBtn.Text = _password.UseSystemPasswordChar ? "Show" : "Hide";
        };
        Controls.Add(showBtn);

        y += 56;
        Controls.Add(Pos(UiTheme.MakeLabel("Notes / Rank (optional)", muted: true), 20, y));
        _notes = UiTheme.MakeTextBox(placeholder: "Diamond Tank · SoloQ");
        _notes.SetBounds(20, y + 20, 382, 26);
        _notes.Text = existing?.Notes ?? string.Empty;
        Controls.Add(_notes);

        y += 60;
        var cancelBtn = UiTheme.MakeButton("Cancel", width: 92, height: 32);
        cancelBtn.Location = new Point(212, y);
        cancelBtn.DialogResult = DialogResult.Cancel;
        Controls.Add(cancelBtn);

        var saveBtn = UiTheme.MakeButton(_isEdit ? "Save Changes" : "Add Account", primary: true, width: 112, height: 32);
        saveBtn.Location = new Point(310, y);
        saveBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_label.Text))
            {
                MessageBox.Show(this, "Enter a short label for this account.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _label.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(_login.Text))
            {
                MessageBox.Show(this, "Enter the login email or username.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _login.Focus();
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(saveBtn);

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiTheme.ApplyDarkTitleBar(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (DialogResult != DialogResult.OK) _password.Clear();
        base.OnFormClosed(e);
    }

    private static Control Pos(Control c, int x, int y)
    {
        c.Location = new Point(x, y);
        return c;
    }
}

internal sealed class SettingsDialog : Form
{
    private readonly ComboBox _modeBox;
    private readonly TextBox _newPass;
    private readonly TextBox _confirmPass;
    private readonly Label _passHint;
    private readonly NumericUpDown _autoLockNum;
    private readonly NumericUpDown _clipClearNum;
    private readonly CheckBox _prefillBnet;
    private readonly CheckBox _autoSubmitBnet;
    private readonly CheckBox _lockOnMinimize;
    private readonly TextBox _bnetPath;
    private readonly TextBox _riotPath;
    private readonly UnlockMode _originalMode;
    public bool ImportedAccounts { get; private set; }

    public UnlockMode ChosenMode => _modeBox.SelectedIndex switch
    {
        0 => UnlockMode.PassphraseAndDpapi,
        1 => UnlockMode.PinAndDpapi,
        2 => UnlockMode.MasterPassphrase,
        _ => UnlockMode.WindowsDpapi
    };

    public int AutoLockMinutes => (int)_autoLockNum.Value;
    public int ClipboardClearSeconds => (int)_clipClearNum.Value;
    public bool PrefillBattleNetEmail => _prefillBnet.Checked;
    public bool AutoSubmitBattleNetLogin => _autoSubmitBnet.Checked;
    public bool LockOnMinimize => _lockOnMinimize.Checked;
    public string CustomBattleNetPath => _bnetPath.Text.Trim();
    public string CustomRiotClientPath => _riotPath.Text.Trim();

    public byte[] ExtractNewPassphraseUtf8AndClear()
    {
        string raw = _newPass.Text;
        _newPass.Clear();
        _confirmPass.Clear();
        return string.IsNullOrEmpty(raw) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(raw);
    }

    public SettingsDialog(VaultSession session, string vaultPath)
    {
        _originalMode = session.Mode;
        Text = "Security & Launcher Settings — CreepyVault";
        ClientSize = new Size(494, 594);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = UiTheme.Bg;
        ForeColor = UiTheme.Text;
        Font = UiTheme.BodyFont;

        int y = 16;
        Controls.Add(Pos(UiTheme.MakeLabel("Vault Unlock Mode", muted: true), 20, y));
        _modeBox = new ComboBox
        {
            Location = new Point(20, y + 20),
            Width = 434,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = UiTheme.InputBg,
            ForeColor = UiTheme.Text,
            FlatStyle = FlatStyle.Flat
        };
        _modeBox.Items.AddRange([
            "Passphrase + Windows DPAPI (Double-Locked)",
            "PIN + Windows DPAPI (4–12 digits · Quick Unlock)",
            "Master Passphrase Only (PBKDF2-SHA256 + AES-256-GCM)",
            "Windows DPAPI Only (Zero-Password · Current Windows User)"
        ]);
        _modeBox.SelectedIndex = session.Mode switch
        {
            UnlockMode.PassphraseAndDpapi => 0,
            UnlockMode.PinAndDpapi => 1,
            UnlockMode.MasterPassphrase => 2,
            _ => 3
        };
        Controls.Add(_modeBox);

        y += 54;
        _passHint = UiTheme.MakeLabel("New Passphrase (leave blank to keep current passphrase)", muted: true, UiTheme.SmallFont);
        Controls.Add(Pos(_passHint, 20, y));
        _newPass = UiTheme.MakeTextBox(password: true, placeholder: "New passphrase (min 8 chars)");
        _newPass.SetBounds(20, y + 18, 212, 26);
        Controls.Add(_newPass);

        _confirmPass = UiTheme.MakeTextBox(password: true, placeholder: "Confirm passphrase");
        _confirmPass.SetBounds(242, y + 18, 212, 26);
        Controls.Add(_confirmPass);

        _modeBox.SelectedIndexChanged += (_, _) => UpdatePassphraseControls();
        UpdatePassphraseControls();

        y += 58;
        Controls.Add(Pos(UiTheme.MakeLabel("Auto-lock after idle (minutes):", muted: true), 20, y + 4));
        _autoLockNum = new NumericUpDown
        {
            Location = new Point(240, y),
            Width = 70,
            Minimum = 1,
            Maximum = 60,
            Value = Math.Clamp(session.Settings.AutoLockMinutes, 1, 60),
            BackColor = UiTheme.InputBg,
            ForeColor = UiTheme.Text
        };
        Controls.Add(_autoLockNum);

        y += 34;
        Controls.Add(Pos(UiTheme.MakeLabel("Clipboard auto-wipe (seconds):", muted: true), 20, y + 4));
        _clipClearNum = new NumericUpDown
        {
            Location = new Point(240, y),
            Width = 70,
            Minimum = 5,
            Maximum = 60,
            Value = Math.Clamp(session.Settings.ClipboardClearSeconds, 5, 60),
            BackColor = UiTheme.InputBg,
            ForeColor = UiTheme.Text
        };
        Controls.Add(_clipClearNum);

        y += 38;
        _prefillBnet = new CheckBox
        {
            Text = "Reset Battle.net login session & prefill email on Safe Switch",
            Location = new Point(20, y),
            AutoSize = true,
            Checked = session.Settings.PrefillBattleNetEmail,
            ForeColor = UiTheme.Text
        };
        Controls.Add(_prefillBnet);

        y += 28;
        _autoSubmitBnet = new CheckBox
        {
            Text = "Auto-submit Battle.net login (opt-in · Continue → Password → Enter)",
            Location = new Point(20, y),
            AutoSize = true,
            Checked = session.Settings.AutoSubmitBattleNetLogin,
            ForeColor = UiTheme.Text
        };
        Controls.Add(_autoSubmitBnet);

        y += 28;
        _lockOnMinimize = new CheckBox
        {
            Text = "Auto-lock vault when window is minimized",
            Location = new Point(20, y),
            AutoSize = true,
            Checked = session.Settings.LockOnMinimize,
            ForeColor = UiTheme.Text
        };
        Controls.Add(_lockOnMinimize);

        y += 36;
        string detectedBnet = LauncherGuard.ResolveLauncherPath(AccountPlatform.BattleNet, session.Settings) ?? "Not found";
        Controls.Add(Pos(UiTheme.MakeLabel("Battle.net Launcher Override (blank = auto-detect)", muted: true, UiTheme.SmallFont), 20, y));
        _bnetPath = UiTheme.MakeTextBox(placeholder: detectedBnet);
        _bnetPath.SetBounds(20, y + 18, 356, 26);
        _bnetPath.Text = session.Settings.CustomBattleNetPath;
        Controls.Add(_bnetPath);
        var browseBnet = UiTheme.MakeButton("Browse", width: 70, height: 26);
        browseBnet.Location = new Point(384, y + 18);
        browseBnet.Click += (_, _) => PickExe(_bnetPath);
        Controls.Add(browseBnet);

        y += 54;
        string detectedRiot = LauncherGuard.ResolveLauncherPath(AccountPlatform.Riot, session.Settings) ?? "Not found";
        Controls.Add(Pos(UiTheme.MakeLabel("Riot Client Override (blank = auto-detect)", muted: true, UiTheme.SmallFont), 20, y));
        _riotPath = UiTheme.MakeTextBox(placeholder: detectedRiot);
        _riotPath.SetBounds(20, y + 18, 356, 26);
        _riotPath.Text = session.Settings.CustomRiotClientPath;
        Controls.Add(_riotPath);
        var browseRiot = UiTheme.MakeButton("Browse", width: 70, height: 26);
        browseRiot.Location = new Point(384, y + 18);
        browseRiot.Click += (_, _) => PickExe(_riotPath);
        Controls.Add(browseRiot);

        y += 54;
        Controls.Add(Pos(UiTheme.MakeLabel("Portable Encrypted Backup (.cvbak — works on any PC)", muted: true, UiTheme.SmallFont), 20, y));
        var exportBtn = UiTheme.MakeButton("Export Backup...", width: 138, height: 28);
        exportBtn.Location = new Point(20, y + 18);
        exportBtn.Click += (_, _) => RunExportBackup(session);
        Controls.Add(exportBtn);

        var importBtn = UiTheme.MakeButton("Import Backup...", width: 138, height: 28);
        importBtn.Location = new Point(168, y + 18);
        importBtn.Click += (_, _) => RunImportBackup(session);
        Controls.Add(importBtn);

        y += 54;
        Controls.Add(Pos(UiTheme.MakeLabel($"Vault file: {vaultPath}", muted: true, UiTheme.SmallFont), 20, y));

        y += 34;
        var cancelBtn = UiTheme.MakeButton("Cancel", width: 92, height: 32);
        cancelBtn.Location = new Point(238, y);
        cancelBtn.DialogResult = DialogResult.Cancel;
        Controls.Add(cancelBtn);

        var saveBtn = UiTheme.MakeButton("Save & Re-Encrypt", primary: true, width: 136, height: 32);
        saveBtn.Location = new Point(338, y);
        saveBtn.Click += (_, _) => ValidateAndClose();
        Controls.Add(saveBtn);

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
    }

    private void UpdatePassphraseControls()
    {
        bool needsSecret = ChosenMode != UnlockMode.WindowsDpapi;
        bool isPin = ChosenMode == UnlockMode.PinAndDpapi;
        bool mustEnterNew = needsSecret && (_originalMode == UnlockMode.WindowsDpapi || (_originalMode == UnlockMode.PinAndDpapi) != isPin);
        _newPass.Enabled = needsSecret;
        _confirmPass.Enabled = needsSecret;
        _newPass.MaxLength = isPin ? 12 : 256;
        _confirmPass.MaxLength = isPin ? 12 : 256;
        _newPass.PlaceholderText = isPin ? "PIN (4–12 digits)" : "New passphrase (min 8 chars)";
        _confirmPass.PlaceholderText = isPin ? "Confirm PIN" : "Confirm passphrase";
        _passHint.Text = !needsSecret
            ? "Zero-password mode: encrypted with Windows DPAPI (bound to this Windows user)"
            : isPin
                ? (mustEnterNew ? "Set a 4–12 digit PIN (required for PIN + DPAPI mode)" : "New PIN (4–12 digits, leave blank to keep current PIN)")
                : (mustEnterNew ? "Set a Master Passphrase (min 8 chars)" : "New Passphrase (leave blank to keep current passphrase)");
    }

    private void ValidateAndClose()
    {
        bool needsSecret = ChosenMode != UnlockMode.WindowsDpapi;
        bool isPin = ChosenMode == UnlockMode.PinAndDpapi;
        bool mustEnterNew = needsSecret && (_originalMode == UnlockMode.WindowsDpapi || (_originalMode == UnlockMode.PinAndDpapi) != isPin);

        if (needsSecret && (!string.IsNullOrEmpty(_newPass.Text) || mustEnterNew))
        {
            if (isPin)
            {
                if (!VaultStore.IsValidPin(_newPass.Text))
                {
                    MessageBox.Show(this, "PIN must be 4–12 digits (numbers 0–9 only).", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _newPass.Focus();
                    return;
                }
                if (_newPass.Text != _confirmPass.Text)
                {
                    MessageBox.Show(this, "PINs do not match.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _confirmPass.Focus();
                    return;
                }
            }
            else
            {
                if (_newPass.Text.Length < 8)
                {
                    MessageBox.Show(this, "Use at least 8 characters for the master passphrase.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _newPass.Focus();
                    return;
                }
                if (_newPass.Text != _confirmPass.Text)
                {
                    MessageBox.Show(this, "Passphrases do not match.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    _confirmPass.Focus();
                    return;
                }
            }
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private void RunExportBackup(VaultSession session)
    {
        using var passDlg = new BackupPassphraseDialog(confirmMode: true);
        if (passDlg.ShowDialog(this) != DialogResult.OK) return;

        using var saveDlg = new SaveFileDialog
        {
            Filter = "CreepyVault Portable Backup (*.cvbak)|*.cvbak",
            FileName = $"CreepyVault-Backup-{DateTime.Now:yyyy-MM-dd}.cvbak",
            OverwritePrompt = true
        };
        if (saveDlg.ShowDialog(this) != DialogResult.OK) return;

        byte[] passUtf8 = passDlg.ExtractPassphraseUtf8AndClear();
        try
        {
            VaultStore.ExportPortableBackup(saveDlg.FileName, session, passUtf8);
            MessageBox.Show(this, $"Exported {session.Accounts.Count} account(s) to encrypted portable backup:\n{saveDlg.FileName}",
                "CreepyVault Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Export failed: {ex.Message}", "CreepyVault Backup", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passUtf8);
        }
    }

    private void RunImportBackup(VaultSession session)
    {
        using var openDlg = new OpenFileDialog
        {
            Filter = "CreepyVault Portable Backup (*.cvbak)|*.cvbak|All Files (*.*)|*.*",
            CheckFileExists = true
        };
        if (openDlg.ShowDialog(this) != DialogResult.OK) return;

        using var passDlg = new BackupPassphraseDialog(confirmMode: false);
        if (passDlg.ShowDialog(this) != DialogResult.OK) return;

        byte[] passUtf8 = passDlg.ExtractPassphraseUtf8AndClear();
        try
        {
            using var imported = VaultStore.ImportPortableBackup(openDlg.FileName, passUtf8);
            int count = VaultStore.MergeAccounts(session, imported);
            ImportedAccounts = true;
            MessageBox.Show(this, $"Imported {count} account(s). Click 'Save & Re-Encrypt' to persist them to your local vault.",
                "CreepyVault Import", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (CryptographicException ex)
        {
            MessageBox.Show(this, $"Wrong backup passphrase or invalid backup file.\n({ex.Message})",
                "CreepyVault Import", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Import failed: {ex.Message}", "CreepyVault Import", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passUtf8);
        }
    }

    private void PickExe(TextBox target)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Executables (*.exe)|*.exe",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            target.Text = dlg.FileName;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiTheme.ApplyDarkTitleBar(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (DialogResult != DialogResult.OK)
        {
            _newPass.Clear();
            _confirmPass.Clear();
        }
        base.OnFormClosed(e);
    }

    private static Control Pos(Control c, int x, int y)
    {
        c.Location = new Point(x, y);
        return c;
    }
}

internal sealed class BackupPassphraseDialog : Form
{
    private readonly TextBox _pass;
    private readonly TextBox? _confirm;

    public byte[] ExtractPassphraseUtf8AndClear()
    {
        string raw = _pass.Text;
        _pass.Clear();
        _confirm?.Clear();
        return string.IsNullOrEmpty(raw) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(raw);
    }

    public BackupPassphraseDialog(bool confirmMode)
    {
        Text = confirmMode ? "Set Backup Passphrase — CreepyVault" : "Enter Backup Passphrase — CreepyVault";
        ClientSize = new Size(380, confirmMode ? 176 : 138);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = UiTheme.Bg;
        ForeColor = UiTheme.Text;
        Font = UiTheme.BodyFont;

        var lbl = UiTheme.MakeLabel(
            confirmMode ? "Choose a passphrase (min 8 chars) for this portable .cvbak:" : "Enter the passphrase used to encrypt this .cvbak:",
            muted: true, UiTheme.SmallFont);
        lbl.Location = new Point(18, 16);
        Controls.Add(lbl);

        _pass = UiTheme.MakeTextBox(password: true, placeholder: "Backup passphrase");
        _pass.SetBounds(18, 38, 344, 26);
        Controls.Add(_pass);

        int btnY = 82;
        if (confirmMode)
        {
            _confirm = UiTheme.MakeTextBox(password: true, placeholder: "Confirm backup passphrase");
            _confirm.SetBounds(18, 74, 344, 26);
            Controls.Add(_confirm);
            btnY = 120;
        }

        var cancelBtn = UiTheme.MakeButton("Cancel", width: 86, height: 30);
        cancelBtn.Location = new Point(176, btnY);
        cancelBtn.DialogResult = DialogResult.Cancel;
        Controls.Add(cancelBtn);

        var okBtn = UiTheme.MakeButton(confirmMode ? "Continue" : "Decrypt", primary: true, width: 92, height: 30);
        okBtn.Location = new Point(270, btnY);
        okBtn.Click += (_, _) =>
        {
            if (confirmMode)
            {
                if (_pass.Text.Length < 8)
                {
                    MessageBox.Show(this, "Use at least 8 characters for the backup passphrase.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (_pass.Text != _confirm!.Text)
                {
                    MessageBox.Show(this, "Passphrases do not match.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            else if (string.IsNullOrEmpty(_pass.Text))
            {
                MessageBox.Show(this, "Enter the backup passphrase.", "CreepyVault", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(okBtn);

        AcceptButton = okBtn;
        CancelButton = cancelBtn;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiTheme.ApplyDarkTitleBar(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (DialogResult != DialogResult.OK)
        {
            _pass.Clear();
            _confirm?.Clear();
        }
        base.OnFormClosed(e);
    }
}
