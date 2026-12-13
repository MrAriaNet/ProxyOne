using ProxyOne.App.Ui;
using ProxyOne.Core.Proxy;

namespace ProxyOne.App.Forms;

public sealed class MonitorForm : Form
{
    private readonly ProxyHost _host;
    private readonly DataGridView _connections = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly DataGridView _slots = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Label _summary = new() { AutoSize = true };
    private string? _selectedSlotIp;

    public MonitorForm(ProxyHost host)
    {
        _host = host;
        UiTheme.ApplyForm(this);
        Text = "Monitor";
        ClientSize = new Size(980, 620);
        UiLayout.KeepOnScreen(this, new Size(720, 420));

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = UiTheme.Surface
        };
        UiTheme.AttachHeaderChrome(header);
        header.Controls.Add(new Label
        {
            Text = "Live Monitor",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(20, 14)
        });
        _summary.Font = UiTheme.SmallFont;
        _summary.ForeColor = UiTheme.TextSecondary;
        _summary.Location = new Point(20, 42);
        header.Controls.Add(_summary);

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = UiTheme.BodyFont, Padding = new Point(18, 6) };
        UiTheme.StyleGrid(_connections);
        UiTheme.StyleGrid(_slots);
        var connPage = new TabPage("Connections") { BackColor = UiTheme.AppBg, Padding = new Padding(12) };
        var connCard = UiTheme.CreateCard(accentBar: false);
        connCard.Dock = DockStyle.Fill;
        connCard.Padding = new Padding(1);
        connCard.Controls.Add(_connections);
        connPage.Controls.Add(connCard);

        var slotPage = new TabPage("Online Users") { BackColor = UiTheme.AppBg, Padding = new Padding(12) };
        var slotCard = UiTheme.CreateCard(accentBar: false);
        slotCard.Dock = DockStyle.Fill;
        slotCard.Padding = new Padding(1);
        slotCard.Controls.Add(_slots);
        slotPage.Controls.Add(slotCard);
        tabs.TabPages.Add(connPage);
        tabs.TabPages.Add(slotPage);

        var bottom = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            BackColor = UiTheme.Surface,
            Padding = new Padding(16, 12, 16, 12)
        };
        bottom.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, bottom.Width, 0);
        };
        var disconnect = new Button { Text = "Disconnect Selected", AutoSize = true, MinimumSize = new Size(150, 36) };
        UiTheme.StylePrimaryButton(disconnect, danger: true);
        disconnect.Click += (_, _) => DisconnectSelected();
        var close = new Button { Text = "Close", AutoSize = true, MinimumSize = new Size(90, 36), Margin = new Padding(8, 0, 0, 0) };
        UiTheme.StyleSecondaryButton(close);
        close.Click += (_, _) => Close();
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };
        flow.Controls.Add(disconnect);
        flow.Controls.Add(close);
        bottom.Controls.Add(flow);

        Controls.Add(tabs);
        Controls.Add(bottom);
        Controls.Add(header);
        RefreshData();
        _timer.Tick += (_, _) => RefreshData();
        _timer.Start();
        FormClosed += (_, _) => _timer.Stop();
    }

    private void RefreshData()
    {
        _host.Sessions.Sweep();
        var selectedConn = _connections.CurrentRow?.Cells["Id"]?.Value?.ToString();
        var selectedUser = _slots.CurrentRow?.Cells["User"]?.Value?.ToString();
        var selectedIp = _slots.CurrentRow?.Cells["ClientIP"]?.Value?.ToString() ?? _selectedSlotIp;
        _selectedSlotIp = selectedIp;

        _connections.DataSource = _host.Connections.Snapshot.Select(c => new
        {
            Id = c.Id.ToString(),
            User = string.IsNullOrEmpty(c.UserName) ? "—" : c.UserName,
            Client = c.ClientIp,
            c.Service,
            c.Target,
            Up = FormatBytes(c.BytesUp),
            Down = FormatBytes(c.BytesDown),
            Started = c.StartedAt.ToLocalTime().ToString("HH:mm:ss")
        }).ToList();
        if (_connections.Columns.Contains("Id"))
        {
            _connections.Columns["Id"]!.Visible = false;
        }

        _slots.DataSource = _host.Sessions.Snapshot.Select(s => new
        {
            User = s.UserName,
            ClientIP = s.ClientIp,
            Connections = s.OpenConnections,
            Idle = s.IdleDeadlineUtc.HasValue
                ? Math.Max(0, (int)(s.IdleDeadlineUtc.Value - DateTime.UtcNow).TotalSeconds) + "s"
                : "active"
        }).ToList();
        if (_slots.Columns.Contains("ClientIP"))
        {
            _slots.Columns["ClientIP"]!.HeaderText = "Client IP";
        }

        _summary.Text =
            $"{_host.Connections.Count} active connection(s)  ·  {_host.Sessions.Snapshot.Count} online user slot(s)";

        RestoreSelection(_connections, "Id", selectedConn);
        if (selectedUser is not null)
        {
            foreach (DataGridViewRow row in _slots.Rows)
            {
                if (row.Cells["User"].Value?.ToString() == selectedUser &&
                    row.Cells["ClientIP"].Value?.ToString() == selectedIp)
                {
                    row.Selected = true;
                    break;
                }
            }
        }
    }

    private static void RestoreSelection(DataGridView grid, string column, string? value)
    {
        if (value is null || !grid.Columns.Contains(column))
        {
            return;
        }

        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.Cells[column].Value?.ToString() == value)
            {
                row.Selected = true;
                break;
            }
        }
    }

    private void DisconnectSelected()
    {
        if (_slots.Focused || (_slots.SelectedRows.Count > 0 && !_connections.Focused))
        {
            if (_slots.CurrentRow is null)
            {
                return;
            }

            var user = _slots.CurrentRow.Cells["User"].Value?.ToString() ?? string.Empty;
            var ip = _slots.CurrentRow.Cells["ClientIP"].Value?.ToString() ?? string.Empty;
            _host.DisconnectSlot(user, ip);
            return;
        }

        if (_connections.CurrentRow is null || !_connections.Columns.Contains("Id"))
        {
            return;
        }

        if (Guid.TryParse(_connections.CurrentRow.Cells["Id"].Value?.ToString(), out var id))
        {
            _host.Connections.Disconnect(id);
        }
    }

    private static string FormatBytes(long value)
    {
        if (value < 1024) return $"{value} B";
        if (value < 1024 * 1024) return $"{value / 1024.0:0.#} KB";
        return $"{value / (1024.0 * 1024.0):0.##} MB";
    }
}
