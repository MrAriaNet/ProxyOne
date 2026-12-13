namespace ProxyOne.App.Ui;

internal sealed class MetricCard : Panel
{
    private readonly Label _value;
    private readonly Label _caption;

    public MetricCard(string caption)
    {
        BackColor = UiTheme.Surface;
        Size = new Size(170, 84);
        Padding = new Padding(14);
        _caption = new Label
        {
            Text = caption.ToUpperInvariant(),
            AutoSize = true,
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextMuted,
            Location = new Point(14, 14)
        };
        _value = new Label
        {
            Text = "0",
            AutoSize = true,
            Font = UiTheme.MetricFont,
            ForeColor = UiTheme.TextPrimary,
            Location = new Point(14, 36)
        };
        Controls.Add(_caption);
        Controls.Add(_value);
        Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            using var accent = new SolidBrush(UiTheme.Accent);
            e.Graphics.FillRectangle(accent, 0, 0, 4, Height);
        };
    }

    public void SetValue(string value) => _value.Text = value;
}

internal sealed class StatusBadge : Control
{
    private bool _running;

    public StatusBadge()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Font = UiTheme.BodyBoldFont;
        Size = new Size(112, 30);
        Text = "Stopped";
    }

    public void SetRunning(bool running)
    {
        if (_running == running && Text.Length > 0)
        {
            return;
        }

        _running = running;
        Text = running ? "Running" : "Stopped";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.HeaderBg);
        var fill = _running ? Color.FromArgb(34, 92, 66) : Color.FromArgb(96, 44, 38);
        var dot = _running ? Color.FromArgb(120, 220, 160) : Color.FromArgb(240, 140, 128);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = UiTheme.RoundedRect(rect, Height / 2))
        using (var brush = new SolidBrush(fill))
        {
            g.FillPath(brush, path);
        }

        const int dotSize = 8;
        using (var brush = new SolidBrush(dot))
        {
            g.FillEllipse(brush, 14, (Height - dotSize) / 2, dotSize, dotSize);
        }

        var textRect = new Rectangle(30, 0, Width - 38, Height);
        TextRenderer.DrawText(g, Text, Font, textRect, UiTheme.HeaderText,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
    }
}

/// <summary>Clickable tile with a bold title and a muted description line.</summary>
internal sealed class ActionTile : Control
{
    private readonly string _subtitle;
    private bool _hover;
    private bool _pressed;

    public ActionTile(string title, string subtitle)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Text = title;
        _subtitle = subtitle;
        AccessibleName = title;
        AccessibleDescription = subtitle;
        AccessibleRole = AccessibleRole.PushButton;
        Height = 56;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public void PerformClick() => OnClick(EventArgs.Empty);

    protected override AccessibleObject CreateAccessibilityInstance() => new TileAccessibleObject(this);

    private sealed class TileAccessibleObject(ActionTile owner) : ControlAccessibleObject(owner)
    {
        public override string DefaultAction => "Press";
        public override AccessibleRole Role => AccessibleRole.PushButton;
        public override void DoDefaultAction() => owner.PerformClick();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            OnClick(EventArgs.Empty);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? UiTheme.Surface);
        var back = _pressed ? UiTheme.AccentSoftPressed : _hover ? UiTheme.AccentSoft : UiTheme.Surface;
        var border = _hover || Focused ? UiTheme.Accent : UiTheme.Border;
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = UiTheme.RoundedRect(rect, 8))
        {
            using var brush = new SolidBrush(back);
            g.FillPath(brush, path);
            using var pen = new Pen(border);
            g.DrawPath(pen, path);
        }

        const int left = 16;
        var titleHeight = TextRenderer.MeasureText(Text, UiTheme.BodyBoldFont).Height;
        var subHeight = TextRenderer.MeasureText(_subtitle, UiTheme.SmallFont).Height;
        var top = Math.Max(4, (Height - titleHeight - subHeight - 2) / 2);
        var width = Width - left - 34;
        TextRenderer.DrawText(g, Text, UiTheme.BodyBoldFont, new Rectangle(left, top, width, titleHeight),
            UiTheme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, _subtitle, UiTheme.SmallFont, new Rectangle(left, top + titleHeight + 2, width, subHeight),
            UiTheme.TextMuted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "›", UiTheme.SectionFont, new Rectangle(Width - 30, 0, 20, Height),
            _hover ? UiTheme.Accent : UiTheme.TextMuted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}

/// <summary>
/// Password box with a Show/Hide toggle. The outer height matches a normal text field.
/// </summary>
internal sealed class PasswordEntry : Panel
{
    private readonly TextBox _text = new()
    {
        BorderStyle = BorderStyle.FixedSingle,
        UseSystemPasswordChar = true,
        Dock = DockStyle.Fill,
        Font = UiTheme.BodyFont,
        TabIndex = 0
    };
    private readonly Button _toggle = new()
    {
        Text = "Show",
        Dock = DockStyle.Right,
        Width = 58,
        FlatStyle = FlatStyle.Flat,
        Cursor = Cursors.Hand,
        Font = UiTheme.SmallFont,
        TabStop = false,
        Padding = new Padding(0),
        TextAlign = ContentAlignment.MiddleCenter
    };

    public int FieldHeight { get; }

    public string Value
    {
        get => _text.Text;
        set => _text.Text = value ?? string.Empty;
    }

    public PasswordEntry()
    {
        UiTheme.StyleTextBox(_text);
        FieldHeight = Math.Max(_text.PreferredSize.Height, UiLayout.StandardFieldHeight);
        if (FieldHeight is < 20 or > 32)
        {
            FieldHeight = UiLayout.StandardFieldHeight;
        }

        Height = FieldHeight;
        MinimumSize = new Size(80, FieldHeight);
        MaximumSize = new Size(4000, FieldHeight);
        Margin = new Padding(0);
        BackColor = UiTheme.AppBg;
        TabStop = false;

        _toggle.Height = FieldHeight;
        _toggle.BackColor = UiTheme.Surface;
        _toggle.ForeColor = UiTheme.TextSecondary;
        _toggle.FlatAppearance.BorderSize = 1;
        _toggle.FlatAppearance.BorderColor = UiTheme.BorderStrong;
        _toggle.FlatAppearance.MouseOverBackColor = UiTheme.AccentSoft;
        _toggle.FlatAppearance.MouseDownBackColor = UiTheme.AccentSoftPressed;
        _toggle.Click += (_, _) => Toggle();

        var gap = new Panel
        {
            Width = 6,
            Dock = DockStyle.Right,
            BackColor = UiTheme.AppBg
        };
        // Last added is docked first, so the button keeps the right edge.
        Controls.Add(_text);
        Controls.Add(gap);
        Controls.Add(_toggle);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _text.Focus();
    }

    private void Toggle()
    {
        var reveal = _text.UseSystemPasswordChar;
        var value = _text.Text;
        _text.UseSystemPasswordChar = !reveal;
        _text.Text = value;
        _text.SelectionStart = _text.TextLength;
        _toggle.Text = reveal ? "Hide" : "Show";
    }
}

internal sealed class ServiceRow : Panel
{
    public CheckBox Enable { get; }
    public NumericUpDown Port { get; }

    public ServiceRow(string title, string hint)
    {
        Height = 40;
        MinimumSize = new Size(320, 40);
        Margin = new Padding(0);
        BackColor = Color.Transparent;
        Enable = new CheckBox
        {
            Text = title,
            AutoSize = true,
            Font = UiTheme.BodyBoldFont,
            ForeColor = UiTheme.TextPrimary,
            Location = new Point(4, 10)
        };
        var hintLabel = new Label
        {
            Text = hint,
            AutoSize = true,
            UseMnemonic = false,
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextMuted,
            Location = new Point(150, 13)
        };
        var portLabel = new Label
        {
            Text = "Port",
            AutoSize = true,
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextMuted,
            Location = new Point(300, 13)
        };
        Port = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 65535,
            Width = 84,
            Font = UiTheme.BodyFont,
            Location = new Point(336, 8),
            BorderStyle = BorderStyle.FixedSingle,
            TextAlign = HorizontalAlignment.Left
        };
        Controls.Add(Enable);
        Controls.Add(hintLabel);
        Controls.Add(portLabel);
        Controls.Add(Port);
        Resize += (_, _) =>
        {
            Port.Left = Math.Max(336, Width - Port.Width - 8);
            portLabel.Left = Port.Left - 36;
        };
        Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        };
    }
}
