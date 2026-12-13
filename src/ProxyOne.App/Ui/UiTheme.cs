namespace ProxyOne.App.Ui;

internal static class UiTheme
{
    public static readonly Color AppBg = Color.FromArgb(244, 241, 234);
    public static readonly Color Surface = Color.FromArgb(255, 252, 248);
    public static readonly Color SurfaceAlt = Color.FromArgb(248, 245, 239);
    public static readonly Color Border = Color.FromArgb(228, 221, 210);
    public static readonly Color BorderStrong = Color.FromArgb(208, 198, 184);
    public static readonly Color TextPrimary = Color.FromArgb(28, 26, 23);
    public static readonly Color TextSecondary = Color.FromArgb(92, 84, 74);
    public static readonly Color TextMuted = Color.FromArgb(138, 128, 114);
    public static readonly Color Accent = Color.FromArgb(28, 78, 74);
    public static readonly Color AccentHover = Color.FromArgb(20, 58, 55);
    public static readonly Color AccentPressed = Color.FromArgb(14, 46, 44);
    public static readonly Color AccentSoft = Color.FromArgb(230, 240, 238);
    public static readonly Color AccentSoftPressed = Color.FromArgb(210, 226, 222);
    public static readonly Color Success = Color.FromArgb(30, 122, 78);
    public static readonly Color SuccessSoft = Color.FromArgb(228, 243, 234);
    public static readonly Color Danger = Color.FromArgb(158, 59, 50);
    public static readonly Color DangerHover = Color.FromArgb(132, 44, 38);
    public static readonly Color DangerPressed = Color.FromArgb(112, 36, 32);
    public static readonly Color DangerSoft = Color.FromArgb(248, 236, 233);
    public static readonly Color HeaderBg = Color.FromArgb(20, 24, 22);
    public static readonly Color HeaderText = Color.FromArgb(246, 243, 236);
    public static readonly Color HeaderMuted = Color.FromArgb(168, 160, 148);
    public static readonly Color SidebarBg = Color.FromArgb(250, 247, 242);
    public static readonly Color GridHeader = Color.FromArgb(240, 236, 228);
    public static readonly Color GridAlt = Color.FromArgb(250, 247, 242);

    public static Font TitleFont { get; } = new("Segoe UI", 16f, FontStyle.Bold, GraphicsUnit.Point);
    public static Font SectionFont { get; } = new("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Point);
    public static Font BodyFont { get; } = new("Segoe UI", 9.25f, FontStyle.Regular, GraphicsUnit.Point);
    public static Font BodyBoldFont { get; } = new("Segoe UI", 9.25f, FontStyle.Bold, GraphicsUnit.Point);
    public static Font SmallFont { get; } = new("Segoe UI", 8.5f, FontStyle.Regular, GraphicsUnit.Point);
    public static Font MetricFont { get; } = new("Segoe UI", 18f, FontStyle.Bold, GraphicsUnit.Point);

    public static void ApplyForm(Form form)
    {
        form.Font = BodyFont;
        form.BackColor = AppBg;
        form.ForeColor = TextPrimary;
        form.StartPosition = form is MainFormMarker ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
    }

    public static void StylePrimaryButton(Button button, bool danger = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.Cursor = Cursors.Hand;
        button.Font = BodyBoldFont;
        button.Height = Math.Max(button.Height, 36);
        button.Padding = new Padding(8, 0, 8, 0);
        button.BackColor = danger ? Danger : Accent;
        button.ForeColor = Color.White;
        button.FlatAppearance.MouseOverBackColor = danger ? DangerHover : AccentHover;
        button.FlatAppearance.MouseDownBackColor = danger ? DangerPressed : AccentPressed;
    }

    public static void StyleSecondaryButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = BorderStrong;
        button.Cursor = Cursors.Hand;
        button.Font = BodyBoldFont;
        button.Height = Math.Max(button.Height, 36);
        button.Padding = new Padding(8, 0, 8, 0);
        button.BackColor = Surface;
        button.ForeColor = TextPrimary;
        button.FlatAppearance.MouseOverBackColor = AccentSoft;
        button.FlatAppearance.MouseDownBackColor = AccentSoftPressed;
    }

    public static void StyleGhostButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.Cursor = Cursors.Hand;
        button.Font = BodyBoldFont;
        button.Height = Math.Max(button.Height, 34);
        button.BackColor = Color.Transparent;
        button.ForeColor = TextSecondary;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(232, 238, 244);
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(220, 228, 236);
    }

    public static void StyleTextBox(Control control)
    {
        control.Font = BodyFont;
        control.BackColor = Surface;
        control.ForeColor = TextPrimary;
        if (control is TextBox textBox)
        {
            textBox.BorderStyle = BorderStyle.FixedSingle;
        }
    }

    public static void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = Surface;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.AllowUserToResizeRows = false;
        grid.AllowUserToAddRows = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.GridColor = Border;
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Surface,
            ForeColor = TextPrimary,
            SelectionBackColor = AccentSoft,
            SelectionForeColor = TextPrimary,
            Font = BodyFont,
            Padding = new Padding(6, 4, 6, 4)
        };
        grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = GridAlt,
            ForeColor = TextPrimary,
            SelectionBackColor = AccentSoft,
            SelectionForeColor = TextPrimary,
            Font = BodyFont,
            Padding = new Padding(6, 4, 6, 4)
        };
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = GridHeader,
            ForeColor = TextSecondary,
            Font = BodyBoldFont,
            SelectionBackColor = GridHeader,
            SelectionForeColor = TextSecondary,
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(8, 6, 8, 6)
        };
        grid.ColumnHeadersHeight = 38;
        grid.RowTemplate.Height = 36;
    }

    public static Panel CreateCard(string? title = null, bool accentBar = true)
    {
        var card = new Panel
        {
            BackColor = Surface,
            Padding = new Padding(16),
            Margin = new Padding(0)
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(Border);
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            if (!accentBar)
            {
                return;
            }

            using var accent = new SolidBrush(Accent);
            e.Graphics.FillRectangle(accent, 0, 0, card.Width, 3);
        };

        if (!string.IsNullOrWhiteSpace(title))
        {
            var label = new Label
            {
                Text = title,
                Font = SectionFont,
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(16, 14)
            };
            card.Controls.Add(label);
        }

        return card;
    }

    public static System.Drawing.Drawing2D.GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        var d = Math.Max(1, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void AttachHeaderChrome(Control header)
    {
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Border);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            using var accent = new SolidBrush(Accent);
            e.Graphics.FillRectangle(accent, 20, header.Height - 3, 42, 3);
        };
    }

    public static Label CreateMutedLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = TextSecondary,
        Font = SmallFont
    };
}

/// <summary>Marker used only so theme helpers can detect the main window.</summary>
internal interface MainFormMarker;
