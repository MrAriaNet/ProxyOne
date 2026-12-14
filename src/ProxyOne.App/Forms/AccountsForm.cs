using System.Text.Json;
using ProxyOne.App.Ui;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.App.Forms;

public sealed class AccountsForm : Form
{
    private readonly ProxyHost _host;
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToDeleteRows = false
    };
    private readonly ComboBox _permitMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly Button _showPasswords;
    private readonly Button _toggleAccount;
    private bool _passwordsVisible;

    public AccountsForm(ProxyHost host)
    {
        _host = host;
        UiTheme.ApplyForm(this);
        Text = "Accounts";
        ClientSize = new Size(1240, 620);
        UiLayout.KeepOnScreen(this, new Size(720, 420));
        if (Owner?.Icon is not null) Icon = Owner.Icon;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = UiTheme.Surface,
            Padding = new Padding(20, 0, 20, 0)
        };
        UiTheme.AttachHeaderChrome(header);
        var title = new Label
        {
            Text = "Account Management",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(20, 14)
        };
        var subtitle = new Label
        {
            Text = "Create, edit, or bulk-update limits, including upload and download allowances.",
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextSecondary,
            AutoSize = true,
            Location = new Point(20, 40)
        };
        _permitMode.Items.AddRange(["Permit All", "Permit Only"]);
        _permitMode.SelectedIndex = host.Settings.PermitMode == PermitMode.PermitOnly ? 1 : 0;
        _permitMode.SelectedIndexChanged += (_, _) =>
        {
            var settings = _host.Settings;
            settings.PermitMode = _permitMode.SelectedIndex == 1 ? PermitMode.PermitOnly : PermitMode.PermitAll;
            _host.SettingsStore.Save(settings);
        };
        var permitLabel = new Label
        {
            Text = "Permit mode",
            AutoSize = true,
            Font = UiTheme.BodyBoldFont,
            ForeColor = UiTheme.TextSecondary,
            Margin = new Padding(0, 0, 0, 4)
        };
        var permit = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 12, 20, 0),
            BackColor = UiTheme.Surface
        };
        permit.Controls.Add(permitLabel);
        permit.Controls.Add(_permitMode);
        var titles = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.Surface };
        titles.Controls.Add(title);
        titles.Controls.Add(subtitle);
        header.Controls.Add(titles);
        header.Controls.Add(permit);

        var shell = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(20, 0, 20, 20),
            BackColor = UiTheme.AppBg
        };
        var card = UiTheme.CreateCard(accentBar: false);
        card.Dock = DockStyle.Fill;
        card.Padding = new Padding(1);
        UiTheme.StyleGrid(_grid);
        _grid.MultiSelect = true;
        _grid.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        var toolbar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 64,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(0, 14, 0, 12),
            BackColor = UiTheme.AppBg
        };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var accountActions = ButtonRow();
        accountActions.Controls.Add(MakePrimary("+  New account", NewAccount));
        accountActions.Controls.Add(MakeSecondary("Edit", EditAccount));
        accountActions.Controls.Add(MakeSecondary("Bulk edit", BulkEdit));
        _toggleAccount = MakeSecondary("Disable", ToggleAccount);
        accountActions.Controls.Add(_toggleAccount);
        var delete = MakeSecondary("Delete", DeleteAccount);
        delete.ForeColor = UiTheme.Danger;
        delete.FlatAppearance.MouseOverBackColor = UiTheme.DangerSoft;
        accountActions.Controls.Add(delete);
        var viewActions = ButtonRow();
        _showPasswords = MakeSecondary("Show passwords", TogglePasswords);
        _showPasswords.Margin = new Padding(0);
        viewActions.Controls.Add(_showPasswords);
        toolbar.Controls.Add(accountActions, 0, 0);
        toolbar.Controls.Add(viewActions, 1, 0);

        shell.Controls.Add(card);
        shell.Controls.Add(toolbar);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = UiTheme.Surface,
            Padding = new Padding(20, 14, 20, 14)
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, bottom.Width, 0);
        };
        var tools = ButtonRow();
        tools.Controls.Add(MakeSecondary("User groups", (_, _) =>
        {
            using var f = new UserGroupsForm(_host);
            f.ShowDialog(this);
            LoadAccounts();
        }));
        tools.Controls.Add(MakeSecondary("Site report", (_, _) =>
        {
            using var f = new SiteReportForm(_host, SelectedAccount()?.UserName);
            f.ShowDialog(this);
        }));
        tools.Controls.Add(MakeSecondary("Web filters", (_, _) =>
        {
            using var f = new WebFilterForm(_host);
            f.ShowDialog(this);
            LoadAccounts();
        }));
        tools.Controls.Add(MakeSecondary("Time schedules", (_, _) =>
        {
            using var f = new TimeScheduleForm(_host);
            f.ShowDialog(this);
            LoadAccounts();
        }));
        tools.Controls.Add(MakeSecondary("Import", ImportAccounts));
        tools.Controls.Add(MakeSecondary("Export", ExportAccounts));
        tools.Controls.Add(MakeSecondary("LAN scan", LanScan));
        var closeRow = ButtonRow();
        var close = MakeSecondary("Close", (_, _) => Close());
        close.Margin = new Padding(0);
        closeRow.Controls.Add(close);
        bottom.Controls.Add(tools, 0, 0);
        bottom.Controls.Add(closeRow, 1, 0);

        Controls.Add(shell);
        Controls.Add(bottom);
        Controls.Add(header);
        _grid.CellFormatting += ColorAccountRow;
        _grid.SelectionChanged += (_, _) => UpdateToggleButton();
        _grid.DoubleClick += (_, _) => EditAccount(null, EventArgs.Empty);
        LoadAccounts();
    }

    private static FlowLayoutPanel ButtonRow() => new()
    {
        Dock = DockStyle.Fill,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight,
        WrapContents = false,
        Padding = new Padding(0),
        Margin = new Padding(0),
        BackColor = Color.Transparent
    };

    private static Button MakePrimary(string text, EventHandler handler)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(88, 36) };
        UiTheme.StylePrimaryButton(button);
        button.Click += handler;
        return button;
    }

    private static Button MakeSecondary(string text, EventHandler handler)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 8, 0), MinimumSize = new Size(88, 36) };
        UiTheme.StyleSecondaryButton(button);
        button.Click += handler;
        return button;
    }

    private void LoadAccounts()
    {
        var accounts = _host.Store.GetAccounts();
        var groups = _host.Store.GetUserGroups()
            .GroupBy(group => group.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var selectedId = SelectedAccount()?.Id;
        _grid.DataSource = accounts.Select(a => new
        {
            a.Id,
            Status = a.Enabled ? "Active" : "Disabled",
            User = a.UserName,
            Password = _passwordsVisible ? PasswordProtector.Unprotect(a.PasswordProtected) : Mask(a.PasswordProtected),
            Group = string.IsNullOrWhiteSpace(a.GroupName) ? "—" : a.GroupName,
            Auth = AuthLabel(a.AuthType),
            Address = AddressLabel(a),
            Clients = Limit(a.MaxConcurrentClients),
            Connections = Limit(a.MaxConnections),
            Bandwidth = a.BandwidthBytesPerSecond <= 0 ? "Unlimited" : FormatBytes(a.BandwidthBytesPerSecond) + "/s",
            Rules = RulesLabel(a),
            Upload = TrafficQuota.FormatAllowance(a.BytesUploaded, a.MaxUploadBytes, GroupLimit(groups, a, upload: true)),
            Download = TrafficQuota.FormatAllowance(a.BytesDownloaded, a.MaxDownloadBytes, GroupLimit(groups, a, upload: false))
        }).ToList();

        ConfigureColumn("Id", visible: false);
        ConfigureColumn("Status", "Status", 80);
        ConfigureColumn("User", "User", 110);
        ConfigureColumn("Password", "Password", 80);
        ConfigureColumn("Group", "Group", 90);
        ConfigureColumn("Auth", "Sign-in", 110);
        ConfigureColumn("Address", "IP / MAC", 120);
        ConfigureColumn("Clients", "Clients", 62);
        ConfigureColumn("Connections", "Conn.", 62);
        ConfigureColumn("Bandwidth", "Bandwidth", 104);
        ConfigureColumn("Rules", "Filter / schedule", 140);
        ConfigureColumn("Upload", "Upload", 120);
        ConfigureColumn("Download", "Download", 120);

        if (selectedId is { } id)
        {
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.Cells["Id"].Value is int rowId && rowId == id)
                {
                    _grid.CurrentCell = row.Cells["User"];
                    break;
                }
            }
        }

        UpdateToggleButton();
    }

    private void ConfigureColumn(string name, string? header = null, int fillWeight = 100, bool visible = true)
    {
        if (!_grid.Columns.Contains(name))
        {
            return;
        }

        var column = _grid.Columns[name]!;
        column.Visible = visible;
        if (header is not null)
        {
            column.HeaderText = header;
        }

        column.FillWeight = fillWeight;
        column.MinimumWidth = 56;
        column.SortMode = DataGridViewColumnSortMode.NotSortable;
    }

    private static long GroupLimit(Dictionary<string, UserGroup> groups, Account account, bool upload)
    {
        if (string.IsNullOrWhiteSpace(account.GroupName) ||
            !groups.TryGetValue(account.GroupName, out var group))
        {
            return -1;
        }

        return upload ? group.MaxUploadBytes : group.MaxDownloadBytes;
    }

    private static string Limit(long value) => value < 0 ? "∞" : value.ToString();

    private static string AuthLabel(AuthType type) => type switch
    {
        AuthType.UserPassword => "Password",
        AuthType.IpAddress => "IP",
        AuthType.IpRange => "IP range",
        AuthType.MacAddress => "MAC",
        AuthType.IpAndUserPassword => "IP + password",
        AuthType.MacAndUserPassword => "MAC + password",
        AuthType.IpAndMac => "IP + MAC",
        _ => type.ToString()
    };

    private static string AddressLabel(Account account)
    {
        if (!string.IsNullOrWhiteSpace(account.IpRangeStart) || !string.IsNullOrWhiteSpace(account.IpRangeEnd))
        {
            return $"{account.IpRangeStart} – {account.IpRangeEnd}";
        }

        var parts = new[] { account.IpAddress, account.MacAddress }.Where(p => !string.IsNullOrWhiteSpace(p));
        var text = string.Join("  ·  ", parts);
        return text.Length == 0 ? "—" : text;
    }

    private static string RulesLabel(Account account)
    {
        var parts = new[] { account.WebFilterName, account.TimeScheduleName }.Where(p => !string.IsNullOrWhiteSpace(p));
        var text = string.Join(" / ", parts);
        return text.Length == 0 ? "—" : text;
    }

    private static string FormatBytes(long value)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = value;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        return $"{size:0.#} {units[unit]}";
    }

    private void ColorAccountRow(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.CellStyle is null || e.RowIndex < 0 || e.ColumnIndex < 0 || !_grid.Columns.Contains("Status"))
        {
            return;
        }

        var disabled = string.Equals(
            _grid.Rows[e.RowIndex].Cells["Status"].Value?.ToString(),
            "Disabled",
            StringComparison.Ordinal);
        if (_grid.Columns[e.ColumnIndex].Name == "Status")
        {
            var color = disabled ? UiTheme.Danger : UiTheme.Success;
            e.CellStyle.ForeColor = color;
            e.CellStyle.SelectionForeColor = color;
            e.CellStyle.Font = UiTheme.BodyBoldFont;
            return;
        }

        if (disabled)
        {
            e.CellStyle.ForeColor = UiTheme.TextMuted;
            e.CellStyle.SelectionForeColor = UiTheme.TextSecondary;
        }
    }

    private void UpdateToggleButton()
    {
        var account = SelectedAccount();
        var enabling = account is { Enabled: false };
        _toggleAccount.Text = enabling ? "Enable" : "Disable";
        if (enabling)
        {
            UiTheme.StylePrimaryButton(_toggleAccount);
        }
        else
        {
            UiTheme.StyleSecondaryButton(_toggleAccount);
        }
    }

    private static string Mask(string? protectedPassword) =>
        string.IsNullOrEmpty(protectedPassword) ? string.Empty : "••••••";

    private void TogglePasswords(object? sender, EventArgs e)
    {
        _passwordsVisible = !_passwordsVisible;
        _showPasswords.Text = _passwordsVisible ? "Hide passwords" : "Show passwords";
        LoadAccounts();
    }

    private Account? SelectedAccount()
    {
        if (_grid.CurrentRow is null || !_grid.Columns.Contains("Id") || _grid.CurrentRow.Cells["Id"].Value is null)
        {
            return null;
        }

        return int.TryParse(_grid.CurrentRow.Cells["Id"].Value.ToString(), out var id)
            ? _host.Store.GetAccountById(id)
            : null;
    }

    private void NewAccount(object? sender, EventArgs e)
    {
        using var form = new AccountEditForm(_host, new Account
        {
            Enabled = true,
            AuthType = AuthType.UserPassword,
            MaxConcurrentClients = 1,
            MaxConnections = -1,
            BandwidthBytesPerSecond = -1,
            AllowedServices = ProxyServices.All
        });
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            LoadAccounts();
        }
    }

    private List<int> SelectedAccountIds()
    {
        var ids = new List<int>();
        if (!_grid.Columns.Contains("Id"))
        {
            return ids;
        }

        foreach (DataGridViewRow row in _grid.SelectedRows)
        {
            if (!row.IsNewRow && int.TryParse(row.Cells["Id"].Value?.ToString(), out var id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private void BulkEdit(object? sender, EventArgs e)
    {
        using var form = new BulkLimitsForm(_host, SelectedAccountIds());
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            LoadAccounts();
        }
    }

    private void EditAccount(object? sender, EventArgs e)
    {
        var account = SelectedAccount();
        if (account is null)
        {
            return;
        }

        using var form = new AccountEditForm(_host, account);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            LoadAccounts();
        }
    }

    private void ToggleAccount(object? sender, EventArgs e)
    {
        var account = SelectedAccount();
        if (account is null)
        {
            MessageBox.Show(this, "Select an account first.", "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var disabling = account.Enabled;
        var prompt = disabling
            ? $"Disable '{account.UserName}'? Open sessions for this user will be disconnected."
            : $"Enable '{account.UserName}'?";
        if (MessageBox.Show(this, prompt, "ProxyOne", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        account.Enabled = !disabling;
        _host.Store.SaveAccount(account);
        if (!account.Enabled)
        {
            _host.DisconnectUser(account.UserName);
        }

        LoadAccounts();
    }

    private void DeleteAccount(object? sender, EventArgs e)
    {
        var account = SelectedAccount();
        if (account is null)
        {
            return;
        }

        if (MessageBox.Show(this, $"Delete account '{account.UserName}'?", "ProxyOne",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        _host.Store.DeleteAccount(account.Id);
        LoadAccounts();
    }

    private void ExportAccounts(object? sender, EventArgs e)
    {
        using var dlg = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "proxyone-accounts.json" };
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var json = JsonSerializer.Serialize(_host.Store.GetAccounts(), new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(dlg.FileName, json);
    }

    private void ImportAccounts(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Account backup (*.json;*.ini)|*.json;*.ini|JSON (*.json)|*.json|CCProxy AccInfo (*.ini)|*.ini"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        List<Account> accounts;
        string source;
        try
        {
            var bytes = File.ReadAllBytes(dlg.FileName);
            var text = CcProxyAccInfoReader.DecodeBytes(bytes);
            if (CcProxyAccInfoReader.LooksLikeAccInfo(text))
            {
                accounts = CcProxyAccInfoReader.Parse(text);
                source = "CCProxy AccInfo";
            }
            else
            {
                accounts = JsonSerializer.Deserialize<List<Account>>(text) ?? new();
                source = "JSON";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not import that file.\n{ex.Message}", "ProxyOne",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (accounts.Count == 0)
        {
            MessageBox.Show(this, "No accounts were found in that file.", "ProxyOne",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (MessageBox.Show(this,
                $"Replace the current account list with {accounts.Count} account(s) from {source}?",
                "ProxyOne", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        EnsureImportedGroups(accounts);
        _host.Store.ReplaceAccounts(accounts);
        LoadAccounts();
        MessageBox.Show(this, $"Imported {accounts.Count} account(s).", "ProxyOne",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void EnsureImportedGroups(IEnumerable<Account> accounts)
    {
        var existing = _host.Store.GetUserGroups()
            .Select(g => g.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in CcProxyAccInfoReader.DistinctGroupNames(accounts))
        {
            if (existing.Contains(name))
            {
                continue;
            }

            _host.Store.SaveUserGroup(new UserGroup { Name = name });
            existing.Add(name);
        }
    }

    private void LanScan(object? sender, EventArgs e)
    {
        var entries = ProxyOne.Core.Networking.ArpTable.GetEntries();
        var lines = entries.Select(x => $"{x.Ip}  {x.Mac}");
        MessageBox.Show(this,
            entries.Count == 0 ? "No ARP entries found." : string.Join(Environment.NewLine, lines.Take(50)),
            "LAN Scan", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
