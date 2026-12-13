namespace ProxyOne.App.Ui;

/// <summary>
/// Keeps windows inside the visible work area and lets long forms scroll
/// instead of compressing the last rows.
/// </summary>
internal static class UiLayout
{
    public static void KeepOnScreen(Form form, Size desiredMinimum)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Load += (_, _) => Fit(form, desiredMinimum);
        form.Shown += (_, _) => Fit(form, desiredMinimum);
    }

    public static void Fit(Form form, Size desiredMinimum)
    {
        var screen = form.Owner is not null
            ? Screen.FromControl(form.Owner)
            : Screen.PrimaryScreen ?? Screen.FromPoint(Cursor.Position);
        var area = screen.WorkingArea;
        const int margin = 16;
        var minW = Math.Min(desiredMinimum.Width, Math.Max(360, area.Width - margin));
        var minH = Math.Min(desiredMinimum.Height, Math.Max(280, area.Height - margin));
        form.MinimumSize = new Size(minW, minH);

        var width = Math.Min(Math.Max(form.Width, minW), Math.Max(minW, area.Width - margin));
        var height = Math.Min(Math.Max(form.Height, minH), Math.Max(minH, area.Height - margin));
        form.Size = new Size(width, height);
        form.Location = new Point(
            area.Left + Math.Max(0, (area.Width - width) / 2),
            area.Top + Math.Max(0, (area.Height - height) / 2));
    }

    public static Panel ScrollHost(Color backColor)
    {
        return new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = backColor
        };
    }

    public static TableLayoutPanel FieldGrid(int labelColumnWidth, Color backColor)
    {
        var panel = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            ColumnCount = 2,
            Padding = new Padding(18, 8, 18, 24),
            Margin = new Padding(0),
            BackColor = backColor,
            GrowStyle = TableLayoutPanelGrowStyle.AddRows
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelColumnWidth));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return panel;
    }

    public static Panel HostFieldGrid(TableLayoutPanel grid)
    {
        // Docking an AutoSize grid inside a scroll panel makes WinForms squash
        // the rows into the visible height, which cuts the last fields in half.
        grid.Dock = DockStyle.None;
        grid.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        grid.AutoSize = true;
        grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        grid.MaximumSize = Size.Empty;
        grid.Margin = new Padding(0);

        var host = ScrollHost(grid.BackColor);
        host.Controls.Add(grid);

        var syncing = false;
        void Sync()
        {
            if (syncing || host.IsDisposed || grid.IsDisposed)
            {
                return;
            }

            syncing = true;
            try
            {
                var width = Math.Max(1, host.ClientSize.Width);
                // AutoSize would grow the grid to the longest string, which
                // opens a horizontal scrollbar and stretches the other fields.
                grid.AutoSize = false;
                grid.MinimumSize = new Size(width, 0);
                grid.MaximumSize = new Size(width, 10000);
                var preferred = grid.GetPreferredSize(new Size(width, 0));
                var height = Math.Max(1, preferred.Height);
                if (grid.Size != new Size(width, height))
                {
                    grid.Size = new Size(width, height);
                }

                if (host.AutoScrollMinSize.Height != height)
                {
                    host.AutoScrollMinSize = new Size(0, height);
                }
            }
            finally
            {
                syncing = false;
            }
        }

        host.Resize += (_, _) => Sync();
        grid.SizeChanged += (_, _) => Sync();
        host.HandleCreated += (_, _) => Sync();
        return host;
    }

    public static TableLayoutPanel TwoColumnGrid(Color backColor, int labelColumnWidth = 132)
    {
        var panel = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 4,
            Padding = new Padding(16, 8, 16, 16),
            Margin = new Padding(0),
            BackColor = backColor,
            GrowStyle = TableLayoutPanelGrowStyle.AddRows
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelColumnWidth));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelColumnWidth));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        return panel;
    }

    public static void AddPair(TableLayoutPanel panel, ref int row, string leftLabel, Control left, string rightLabel, Control right)
    {
        EnsureRow(panel, row);
        panel.Controls.Add(Caption(leftLabel), 0, row);
        PrepareField(left, lockHeight: false);
        panel.Controls.Add(left, 1, row);
        panel.Controls.Add(Caption(rightLabel), 2, row);
        PrepareField(right, lockHeight: false);
        panel.Controls.Add(right, 3, row);
        row++;
    }

    public static void AddSpan(TableLayoutPanel panel, ref int row, string label, Control control, bool lockHeight = false)
    {
        EnsureRow(panel, row);
        panel.Controls.Add(Caption(label), 0, row);
        PrepareField(control, lockHeight);
        panel.Controls.Add(control, 1, row);
        if (panel.ColumnCount > 2)
        {
            panel.SetColumnSpan(control, panel.ColumnCount - 1);
        }

        row++;
    }

    private static void EnsureRow(TableLayoutPanel panel, int row)
    {
        while (panel.RowStyles.Count <= row)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        panel.RowCount = Math.Max(panel.RowCount, row + 1);
    }

    private static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        ForeColor = UiTheme.TextSecondary,
        Font = UiTheme.BodyBoldFont,
        Margin = new Padding(0, 8, 8, 8)
    };

    /// <summary>
    /// Single-line editors keep the font's native height. Filling the cell
    /// stretches the border past the text, which leaves a tall empty box.
    /// </summary>
    internal static int StandardFieldHeight { get; } = MeasureStandardFieldHeight();

    private static int MeasureStandardFieldHeight()
    {
        using var probe = new TextBox
        {
            Font = UiTheme.BodyFont,
            BorderStyle = BorderStyle.FixedSingle
        };
        var height = Math.Max(probe.Height, probe.PreferredSize.Height);
        return height >= 20 ? height : 23;
    }

    private static void PrepareField(Control control, bool lockHeight)
    {
        control.Margin = new Padding(0, 4, 12, 4);
        control.Dock = DockStyle.None;

        if (control is FlowLayoutPanel)
        {
            control.AutoSize = true;
            control.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            control.MinimumSize = new Size(120, 0);
            control.MaximumSize = Size.Empty;
            return;
        }

        if (!lockHeight && control is CheckBox or RadioButton)
        {
            control.AutoSize = true;
            control.Anchor = AnchorStyles.Left;
            control.MaximumSize = Size.Empty;
            return;
        }

        if (lockHeight)
        {
            var locked = Math.Max(control.Height, control.MinimumSize.Height);
            if (locked <= 0)
            {
                locked = StandardFieldHeight;
            }

            FitWide(control, locked);
            return;
        }

        if (control is NumericUpDown number)
        {
            number.BorderStyle = BorderStyle.FixedSingle;
            number.TextAlign = HorizontalAlignment.Left;
            number.Font = UiTheme.BodyFont;
            FitCompact(number, 120);
            return;
        }

        if (control is DateTimePicker)
        {
            FitCompact(control, 176);
            return;
        }

        if (control is TextBox text && !text.Multiline)
        {
            text.BorderStyle = BorderStyle.FixedSingle;
            text.AutoSize = false;
            text.Font = UiTheme.BodyFont;
        }

        FitWide(control, InlineHeight(control));
    }

    /// <summary>Number and date boxes stay the width of their value.</summary>
    private static void FitCompact(Control control, int width)
    {
        var height = StandardFieldHeight;
        control.Dock = DockStyle.None;
        control.Anchor = AnchorStyles.Left;
        control.AutoSize = false;
        control.MinimumSize = new Size(width, height);
        control.MaximumSize = new Size(width, height);
        control.Size = new Size(width, height);
    }

    /// <summary>Text and lists use the column width, but only one text line tall.</summary>
    private static void FitWide(Control control, int height)
    {
        control.Dock = DockStyle.None;
        control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        control.MinimumSize = new Size(80, height);
        control.MaximumSize = new Size(4000, height);
        control.Height = height;
    }

    private static int InlineHeight(Control control)
    {
        if (control is PasswordEntry entry)
        {
            return entry.FieldHeight;
        }

        if (control is TextBox { Multiline: false } text)
        {
            var preferred = text.PreferredSize.Height;
            if (preferred is >= 20 and <= 32)
            {
                return preferred;
            }
        }

        return StandardFieldHeight;
    }

    public static void AddField(TableLayoutPanel panel, ref int row, string label, Control control, bool lockHeight = false)
    {
        while (panel.RowStyles.Count <= row)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        panel.RowCount = Math.Max(panel.RowCount, row + 1);
        panel.Controls.Add(Caption(label), 0, row);
        PrepareField(control, lockHeight);
        panel.Controls.Add(control, 1, row);
        row++;
    }

    public static decimal Clamp(decimal value, decimal minimum, decimal maximum) =>
        Math.Min(maximum, Math.Max(minimum, value));

    public static void SelectOrFirst(ComboBox box, string? value)
    {
        var text = value ?? string.Empty;
        var index = box.FindStringExact(text);
        if (index < 0 && text.Length > 0)
        {
            index = box.Items.Add(text);
        }

        if (index < 0 && box.Items.Count > 0)
        {
            index = 0;
        }

        if (index >= 0)
        {
            box.SelectedIndex = index;
        }
    }
}
