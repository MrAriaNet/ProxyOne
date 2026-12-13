using System.Data;
using System.Text;
using ProxyOne.App.Ui;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.App.Forms;

public sealed class SiteReportForm : Form
{
    private const string AllUsers = "(All users)";
    private static readonly string[] Periods = ["Today", "Yesterday", "Last 7 days", "Last 30 days", "This month", "All time"];
    private static readonly string[] ByteColumns = ["Upload", "Download", "Total"];

    private readonly ProxyHost _host;
    private readonly ComboBox _user = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly ComboBox _period = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly TextBox _search = new() { Width = 200, PlaceholderText = "Filter by site…" };
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false
    };
    private readonly Label _summary = new() { AutoSize = true };
    private readonly DataTable _table = new();

    public SiteReportForm(ProxyHost host, string? userName = null)
    {
        _host = host;
        UiTheme.ApplyForm(this);
        Text = "Site Report";
        ClientSize = new Size(1040, 640);
        UiLayout.KeepOnScreen(this, new Size(760, 440));

        var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = UiTheme.Surface };
        UiTheme.AttachHeaderChrome(header);
        header.Controls.Add(new Label
        {
            Text = "Sites & Traffic per User",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(20, 14)
        });
        _summary.Font = UiTheme.SmallFont;
        _summary.ForeColor = UiTheme.TextSecondary;
        _summary.Location = new Point(20, 42);
        header.Controls.Add(_summary);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 56,
            Padding = new Padding(20, 14, 20, 6),
            BackColor = UiTheme.AppBg,
            WrapContents = false
        };
        toolbar.Controls.Add(Caption("User"));
        toolbar.Controls.Add(_user);
        toolbar.Controls.Add(Caption("Period"));
        toolbar.Controls.Add(_period);
        toolbar.Controls.Add(Caption("Site"));
        toolbar.Controls.Add(_search);
        UiTheme.StyleTextBox(_search);
        var refresh = Btn("Refresh", (_, _) => LoadData());
        refresh.MinimumSize = new Size(88, 28);
        refresh.Margin = new Padding(8, 0, 0, 0);
        toolbar.Controls.Add(refresh);

        _table.Columns.Add("User", typeof(string));
        _table.Columns.Add("Site", typeof(string));
        _table.Columns.Add("Connections", typeof(long));
        _table.Columns.Add("Blocked", typeof(long));
        _table.Columns.Add("Upload", typeof(long));
        _table.Columns.Add("Download", typeof(long));
        _table.Columns.Add("Total", typeof(long));
        _table.Columns.Add("Last seen", typeof(DateTime));
        UiTheme.StyleGrid(_grid);
        _grid.DataSource = _table;
        _grid.CellFormatting += FormatCell;

        var shell = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 6, 20, 16), BackColor = UiTheme.AppBg };
        var card = UiTheme.CreateCard(accentBar: false);
        card.Dock = DockStyle.Fill;
        card.Padding = new Padding(1);
        card.Controls.Add(_grid);
        shell.Controls.Add(card);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Padding = new Padding(16, 12, 16, 12),
            BackColor = UiTheme.Surface
        };
        bottom.Controls.Add(Btn("Open user log folder", OpenLogFolder, primary: true));
        bottom.Controls.Add(Btn("Export CSV", ExportCsv));
        var clear = Btn("Clear history", ClearHistory);
        clear.ForeColor = UiTheme.Danger;
        bottom.Controls.Add(clear);
        bottom.Controls.Add(Btn("Close", (_, _) => Close()));

        Controls.Add(shell);
        Controls.Add(toolbar);
        Controls.Add(bottom);
        Controls.Add(header);

        _period.Items.AddRange(Periods);
        _period.SelectedIndex = 0;
        FillUsers(userName);
        _user.SelectedIndexChanged += (_, _) => LoadData();
        _period.SelectedIndexChanged += (_, _) => LoadData();
        _search.TextChanged += (_, _) => ApplySearch();
        LoadData();
    }

    private static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = UiTheme.BodyBoldFont,
        ForeColor = UiTheme.TextSecondary,
        Margin = new Padding(0, 6, 6, 0)
    };

    private static Button Btn(string text, EventHandler handler, bool primary = false)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(88, 36) };
        if (primary) UiTheme.StylePrimaryButton(b); else UiTheme.StyleSecondaryButton(b);
        b.Click += handler;
        return b;
    }

    private void FillUsers(string? select)
    {
        var names = _host.Store.GetAccounts().Where(a => !a.IsGroup).Select(a => a.UserName)
            .Concat(_host.Store.GetSiteTrafficUsers())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _user.Items.Clear();
        _user.Items.Add(AllUsers);
        foreach (var name in names)
        {
            _user.Items.Add(name);
        }

        var index = select is null ? -1 : _user.FindStringExact(select);
        _user.SelectedIndex = index >= 0 ? index : 0;
    }

    private string? SelectedUser =>
        _user.SelectedItem is string name && name != AllUsers ? name : null;

    private (DateTime From, DateTime To) SelectedRange()
    {
        var today = DateTime.Today;
        return _period.SelectedIndex switch
        {
            1 => (today.AddDays(-1), today.AddDays(-1)),
            2 => (today.AddDays(-6), today),
            3 => (today.AddDays(-29), today),
            4 => (new DateTime(today.Year, today.Month, 1), today),
            5 => (new DateTime(2000, 1, 1), today),
            _ => (today, today)
        };
    }

    private void LoadData()
    {
        _host.SiteTraffic.Flush();
        var user = SelectedUser;
        var (from, to) = SelectedRange();
        var rows = _host.Store.GetSiteTraffic(user, from, to);

        _table.BeginLoadData();
        _table.Rows.Clear();
        foreach (var r in rows)
        {
            _table.Rows.Add(r.UserName, r.Host, r.Connections, r.Blocked, r.BytesUp, r.BytesDown, r.TotalBytes, r.LastSeen);
        }

        _table.EndLoadData();
        if (_grid.Columns.Contains("User"))
        {
            _grid.Columns["User"]!.Visible = user is null;
        }

        if (_grid.Columns.Contains("Site"))
        {
            _grid.Columns["Site"]!.FillWeight = 220;
        }

        ApplySearch();
        var total = rows.Sum(r => r.TotalBytes);
        var blocked = rows.Sum(r => r.Blocked);
        _summary.Text =
            $"{user ?? "All users"}  ·  {_period.SelectedItem}  ·  {rows.Count} site(s)  ·  " +
            $"{SiteTrafficRecorder.FormatBytes(total)} total  ·  {blocked} blocked attempt(s)";
    }

    private void ApplySearch()
    {
        var text = _search.Text.Trim().Replace("'", "''").Replace("[", "[[]").Replace("*", "[*]").Replace("%", "[%]");
        _table.DefaultView.RowFilter = text.Length == 0 ? string.Empty : $"Site LIKE '%{text}%'";
        _table.DefaultView.Sort = string.IsNullOrEmpty(_table.DefaultView.Sort) ? "Total DESC" : _table.DefaultView.Sort;
    }

    private void FormatCell(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Value is null or DBNull)
        {
            return;
        }

        var name = _grid.Columns[e.ColumnIndex].Name;
        if (ByteColumns.Contains(name) && e.Value is long bytes)
        {
            e.Value = SiteTrafficRecorder.FormatBytes(bytes);
            e.FormattingApplied = true;
        }
        else if (name == "Last seen" && e.Value is DateTime seen)
        {
            e.Value = seen.ToString("yyyy-MM-dd HH:mm");
            e.FormattingApplied = true;
        }
        else if (name == "Blocked" && e.Value is long count && count > 0 && e.CellStyle is not null)
        {
            e.CellStyle.ForeColor = UiTheme.Danger;
            e.CellStyle.SelectionForeColor = UiTheme.Danger;
        }
    }

    private void OpenLogFolder(object? sender, EventArgs e)
    {
        var user = SelectedUser;
        if (user is null && _grid.CurrentRow?.Cells["User"].Value is string rowUser)
        {
            user = rowUser;
        }

        var folder = user is null ? AppPaths.UserLogsRoot : AppPaths.UserLogFolder(user);
        Directory.CreateDirectory(folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = folder,
            UseShellExecute = true
        });
    }

    private void ExportCsv(object? sender, EventArgs e)
    {
        var user = SelectedUser ?? "all-users";
        using var dlg = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"proxyone-sites-{user}-{DateTime.Today:yyyy-MM-dd}.csv"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var sb = new StringBuilder("User,Site,Connections,Blocked,UploadBytes,DownloadBytes,TotalBytes,LastSeen\r\n");
        foreach (DataRowView row in _table.DefaultView)
        {
            sb.Append(Csv(row["User"])).Append(',').Append(Csv(row["Site"])).Append(',')
                .Append(row["Connections"]).Append(',').Append(row["Blocked"]).Append(',')
                .Append(row["Upload"]).Append(',').Append(row["Download"]).Append(',').Append(row["Total"]).Append(',')
                .Append(((DateTime)row["Last seen"]).ToString("yyyy-MM-dd HH:mm:ss")).Append("\r\n");
        }

        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
    }

    private static string Csv(object value)
    {
        var text = value.ToString() ?? string.Empty;
        return text.IndexOfAny([',', '"', '\n']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }

    private void ClearHistory(object? sender, EventArgs e)
    {
        var user = SelectedUser;
        var prompt = user is null
            ? "Delete the site history of ALL users? Log files on disk are kept."
            : $"Delete the site history of '{user}'? Log files on disk are kept.";
        if (MessageBox.Show(this, prompt, "ProxyOne", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        _host.SiteTraffic.Flush();
        _host.Store.DeleteSiteTraffic(user);
        LoadData();
    }
}
