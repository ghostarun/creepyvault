using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CreepyVault;

internal static class UiTheme
{
    public static readonly Color Bg = Color.FromArgb(12, 13, 16);
    public static readonly Color Surface = Color.FromArgb(20, 22, 27);
    public static readonly Color SurfaceElevated = Color.FromArgb(26, 29, 36);
    public static readonly Color SurfaceHover = Color.FromArgb(34, 38, 47);
    public static readonly Color InputBg = Color.FromArgb(16, 18, 23);
    public static readonly Color Border = Color.FromArgb(38, 43, 54);
    public static readonly Color BorderStrong = Color.FromArgb(56, 63, 78);
    public static readonly Color Text = Color.FromArgb(240, 242, 246);
    public static readonly Color TextMuted = Color.FromArgb(138, 146, 162);
    public static readonly Color Accent = Color.FromArgb(205, 68, 68);
    public static readonly Color AccentHover = Color.FromArgb(224, 84, 84);
    public static readonly Color AccentPressed = Color.FromArgb(178, 54, 54);
    public static readonly Color SafeGreen = Color.FromArgb(74, 222, 128);
    public static readonly Color SafeGreenBg = Color.FromArgb(18, 38, 28);
    public static readonly Color WarnAmber = Color.FromArgb(245, 183, 79);
    public static readonly Color WarnAmberBg = Color.FromArgb(44, 33, 15);
    public static readonly Color BnetBadge = Color.FromArgb(46, 118, 184);
    public static readonly Color BnetBadgeBg = Color.FromArgb(20, 38, 58);
    public static readonly Color RiotBadge = Color.FromArgb(214, 72, 72);
    public static readonly Color RiotBadgeBg = Color.FromArgb(52, 22, 24);

    public static readonly Font TitleFont = new("Segoe UI Variable Display", 14.5f, FontStyle.Bold);
    public static readonly Font HeadingFont = new("Segoe UI Variable Text", 10.5f, FontStyle.Bold);
    public static readonly Font BodyFont = new("Segoe UI Variable Text", 9.5f, FontStyle.Regular);
    public static readonly Font SmallFont = new("Segoe UI Variable Text", 8.5f, FontStyle.Regular);
    public static readonly Font BadgeFont = new("Segoe UI Variable Text", 7.8f, FontStyle.Bold);
    public static readonly Font MonoFont = new("Consolas", 9f, FontStyle.Regular);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyDarkTitleBar(Form form)
    {
        try
        {
            int useDark = 1;
            DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int)); // DWMWA_USE_IMMUTABLE_DARK_MODE
            int round = 2;
            DwmSetWindowAttribute(form.Handle, 33, ref round, sizeof(int)); // DWMWCP_ROUND
            int borderColor = ColorTranslator.ToWin32(Border);
            DwmSetWindowAttribute(form.Handle, 34, ref borderColor, sizeof(int)); // DWMWA_BORDER_COLOR
            int captionColor = ColorTranslator.ToWin32(Bg);
            DwmSetWindowAttribute(form.Handle, 35, ref captionColor, sizeof(int)); // DWMWA_CAPTION_COLOR
        }
        catch { /* Graceful fallback on older Windows 10/11 builds */ }
    }

    public static void ApplyAppIcon(Form form)
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                form.Icon = Icon.ExtractAssociatedIcon(exe);
        }
        catch { /* Fallback to default icon */ }
    }

    public static PillButton MakeButton(string text, bool primary = false, int width = 104, int height = 34, int radius = 8)
    {
        return new PillButton
        {
            Text = text,
            Width = width,
            Height = height,
            IsPrimary = primary,
            CornerRadius = radius,
            Font = new Font("Segoe UI Variable Text", 9f, primary ? FontStyle.Bold : FontStyle.Regular)
        };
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
            AutoSize = true,
            BackColor = Color.Transparent
        };
    }

    public static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();
        if (d <= 0.5f)
        {
            path.AddRectangle(bounds);
            return path;
        }
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class PillButton : Button
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsPrimary { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsActiveChip { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius { get; set; } = 8;

    private bool _hovered;
    private bool _pressed;

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Bg);

        Color fill;
        Color border;
        Color fg;

        if (!Enabled)
        {
            fill = Color.FromArgb(20, 22, 27);
            border = Color.FromArgb(32, 36, 44);
            fg = Color.FromArgb(84, 90, 102);
        }
        else if (IsPrimary)
        {
            fill = _pressed ? UiTheme.AccentPressed : _hovered ? UiTheme.AccentHover : UiTheme.Accent;
            border = fill;
            fg = Color.White;
        }
        else if (IsActiveChip)
        {
            fill = UiTheme.SurfaceElevated;
            border = UiTheme.Accent;
            fg = UiTheme.Text;
        }
        else
        {
            fill = _pressed ? Color.FromArgb(42, 47, 58) : _hovered ? UiTheme.SurfaceHover : UiTheme.SurfaceElevated;
            border = _hovered ? UiTheme.BorderStrong : UiTheme.Border;
            fg = UiTheme.Text;
        }

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = UiTheme.CreateRoundedRect(rect, CornerRadius);
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);

        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

internal sealed class RoundedCardPanel : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int CornerRadius { get; set; } = 14;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor { get; set; } = UiTheme.Surface;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color BorderColor { get; set; } = UiTheme.Border;

    public RoundedCardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.Surface;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Bg);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = UiTheme.CreateRoundedRect(rect, CornerRadius);
        using (var brush = new SolidBrush(FillColor)) g.FillPath(brush, path);
        using (var pen = new Pen(BorderColor, 1f)) g.DrawPath(pen, path);
    }
}

internal sealed class StatusPillLabel : Control
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color PillBg { get; set; } = UiTheme.SafeGreenBg;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color PillFg { get; set; } = UiTheme.SafeGreen;

    public StatusPillLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Font = UiTheme.SmallFont;
        Height = 26;
        Width = 132;
    }

    public void UpdatePill(string text, Color fg, Color bg)
    {
        Text = text;
        PillFg = fg;
        PillBg = bg;
        Size sz = TextRenderer.MeasureText(text, Font);
        Width = Math.Max(110, sz.Width + 24);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Bg);

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = UiTheme.CreateRoundedRect(rect, Height / 2f);
        using (var brush = new SolidBrush(PillBg)) g.FillPath(brush, path);
        using (var pen = new Pen(Color.FromArgb(70, PillFg), 1f)) g.DrawPath(pen, path);

        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), PillFg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
