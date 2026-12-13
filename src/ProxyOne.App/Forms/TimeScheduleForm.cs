using ProxyOne.App.Ui;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;

namespace ProxyOne.App.Forms;

public sealed class TimeScheduleForm : Form
{
    private readonly ProxyHost _host;
    private readonly ListBox _list = new() { Dock = DockStyle.Left, Width = 180 };
    private readonly TextBox _name = new() { Width = 260 };
    private readonly DayEditor[] _days;
    private TimeScheduleRule? _current;

    public TimeScheduleForm(ProxyHost host)
    {
        _host = host;
        UiTheme.ApplyForm(this);
        Text = "Time Schedule";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ClientSize = new Size(720, 460);
        UiLayout.KeepOnScreen(this, new Size(640, 400));
        _list.BackColor = UiTheme.Surface;
        _list.BorderStyle = BorderStyle.FixedSingle;

        _days = Enum.GetValues<DayOfWeek>().Select(d => new DayEditor(d)).ToArray();
        var editor = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            ColumnCount = 1,
            Padding = new Padding(16, 12, 16, 28),
            BackColor = UiTheme.AppBg,
            GrowStyle = TableLayoutPanelGrowStyle.AddRows
        };
        editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var nameLabel = new Label
        {
            Text = "Name",
            AutoSize = true,
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.BodyBoldFont
        };
        UiTheme.StyleTextBox(_name);
        AddEditorRow(editor, nameLabel);
        AddEditorRow(editor, _name);
        foreach (var day in _days)
        {
            AddEditorRow(editor, day, lockHeight: true);
        }

        var body = UiLayout.HostFieldGrid(editor);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(12),
            BackColor = UiTheme.Surface
        };
        bottom.Controls.Add(Btn("New", NewRule, primary: true));
        bottom.Controls.Add(Btn("Save", SaveRule));
        bottom.Controls.Add(Btn("Delete", DeleteRule));
        bottom.Controls.Add(Btn("Close", (_, _) => Close()));

        Controls.Add(body);
        Controls.Add(WebFilterForm.RuleList(_list));
        Controls.Add(bottom);
        _list.SelectedIndexChanged += (_, _) => LoadSelected();
        Reload();
    }

    private static void AddEditorRow(TableLayoutPanel editor, Control control, bool lockHeight = false)
    {
        var row = editor.RowCount;
        editor.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        editor.RowCount = row + 1;
        control.Margin = new Padding(0, 3, 0, 3);
        control.Dock = DockStyle.None;
        control.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        if (control is TextBox text && !text.Multiline)
        {
            var height = UiLayout.StandardFieldHeight;
            text.AutoSize = false;
            text.MinimumSize = new Size(120, height);
            text.MaximumSize = new Size(4000, height);
            text.Height = height;
        }
        else if (lockHeight && control.Height > 0)
        {
            control.MinimumSize = new Size(Math.Max(control.MinimumSize.Width, 280), control.Height);
            control.MaximumSize = new Size(4000, control.Height);
        }

        editor.Controls.Add(control, 0, row);
    }

    private static Button Btn(string text, EventHandler handler, bool primary = false)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(88, 36) };
        if (primary) UiTheme.StylePrimaryButton(b); else UiTheme.StyleSecondaryButton(b);
        b.Click += handler;
        return b;
    }

    private void Reload()
    {
        _list.Items.Clear();
        foreach (var rule in _host.Store.GetTimeSchedules())
        {
            _list.Items.Add(rule);
        }

        _list.DisplayMember = "Name";
    }

    private void LoadSelected()
    {
        _current = _list.SelectedItem as TimeScheduleRule;
        if (_current is null)
        {
            return;
        }

        _name.Text = _current.Name;
        foreach (var day in _days)
        {
            day.Load(_current.GetDay(day.Day));
        }
    }

    private void NewRule(object? sender, EventArgs e)
    {
        _current = new TimeScheduleRule { Name = "New Schedule" };
        _name.Text = _current.Name;
        foreach (var day in _days)
        {
            day.Load(new DayTimeRange());
        }
    }

    private void SaveRule(object? sender, EventArgs e)
    {
        _current ??= new TimeScheduleRule();
        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            MessageBox.Show(this, "Name is required.", "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _current.Name = _name.Text.Trim();
        foreach (var day in _days)
        {
            var range = day.ToRange();
            switch (day.Day)
            {
                case DayOfWeek.Sunday: _current.Sunday = range; break;
                case DayOfWeek.Monday: _current.Monday = range; break;
                case DayOfWeek.Tuesday: _current.Tuesday = range; break;
                case DayOfWeek.Wednesday: _current.Wednesday = range; break;
                case DayOfWeek.Thursday: _current.Thursday = range; break;
                case DayOfWeek.Friday: _current.Friday = range; break;
                case DayOfWeek.Saturday: _current.Saturday = range; break;
            }
        }

        _host.Store.SaveTimeSchedule(_current);
        Reload();
    }

    private void DeleteRule(object? sender, EventArgs e)
    {
        if (_current is null || _current.Id == 0)
        {
            return;
        }

        _host.Store.DeleteTimeSchedule(_current.Id);
        _current = null;
        Reload();
    }

    private sealed class DayEditor : Panel
    {
        private readonly CheckBox _enabled = new() { AutoSize = true };
        private readonly DateTimePicker _start = new()
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm",
            ShowUpDown = true,
            Width = 72
        };
        private readonly DateTimePicker _end = new()
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm",
            ShowUpDown = true,
            Width = 72
        };
        private readonly Label _to = new()
        {
            Text = "to",
            AutoSize = true,
            ForeColor = UiTheme.TextMuted
        };

        public DayOfWeek Day { get; }

        public DayEditor(DayOfWeek day)
        {
            Day = day;
            var height = UiLayout.StandardFieldHeight;
            Height = height;
            MinimumSize = new Size(320, height);
            Width = 420;
            BackColor = Color.Transparent;
            _enabled.Text = day.ToString();
            _enabled.MinimumSize = new Size(96, 0);
            _start.Width = 72;
            _end.Width = 72;
            Controls.Add(_enabled);
            Controls.Add(_start);
            Controls.Add(_to);
            Controls.Add(_end);
            Resize += (_, _) => LayoutPickers();
        }

        private void LayoutPickers()
        {
            var height = ClientSize.Height;
            _enabled.Location = new Point(0, Math.Max(0, (height - _enabled.Height) / 2));
            _start.Location = new Point(108, Math.Max(0, (height - _start.Height) / 2));
            _to.Location = new Point(_start.Right + 8, Math.Max(0, (height - _to.Height) / 2));
            _end.Location = new Point(_to.Right + 8, _start.Top);
        }

        public void Load(DayTimeRange range)
        {
            _enabled.Checked = range.Enabled;
            _start.Value = DateTime.Today.Add(range.Start);
            _end.Value = DateTime.Today.Add(range.End);
        }

        public DayTimeRange ToRange() => new()
        {
            Enabled = _enabled.Checked,
            Start = _start.Value.TimeOfDay,
            End = _end.Value.TimeOfDay
        };
    }
}
