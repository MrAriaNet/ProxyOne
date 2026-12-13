using ProxyOne.App.Ui;
using ProxyOne.Core.Models;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.App.Forms;

public sealed class OptionsForm : Form
{
    private readonly ProxyHost _host;
    private readonly TextBox _bind = new() { Width = 180 };
    private readonly CheckBox _socks4 = new() { Text = "Enable SOCKS4/4a", AutoSize = true };
    private readonly ComboBox _parentType = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly TextBox _parentHost = new() { Width = 180 };
    private readonly NumericUpDown _parentPort = new() { Minimum = 1, Maximum = 65535, Width = 180 };
    private readonly TextBox _parentUser = new() { Width = 180 };
    private readonly PasswordEntry _parentPass = new();
    private readonly TextBox _smtpHost = new() { Width = 180 };
    private readonly NumericUpDown _smtpPort = new() { Minimum = 1, Maximum = 65535, Width = 180 };
    private readonly TextBox _popHost = new() { Width = 180 };
    private readonly NumericUpDown _popPort = new() { Minimum = 1, Maximum = 65535, Width = 180 };
    private readonly CheckBox _cacheEnabled = new() { Text = "Enable HTTP cache", AutoSize = true };
    private readonly TextBox _cachePath = new() { Width = 260 };
    private readonly NumericUpDown _cacheMb = new() { Minimum = 1, Maximum = 100000, Width = 180 };
    private readonly NumericUpDown _cacheTtl = new() { Minimum = 1, Maximum = 100000, Width = 180 };
    private readonly ComboBox _bandwidthDir = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly CheckBox _remoteAdmin = new() { Text = "Enable remote web admin", AutoSize = true };
    private readonly NumericUpDown _adminPort = new() { Minimum = 1, Maximum = 65535, Width = 180 };
    private readonly PasswordEntry _adminPass = new();
    private readonly CheckBox _protectAccounts = new() { Text = "Protect Accounts window", AutoSize = true };
    private readonly PasswordEntry _accountsPass = new();
    private readonly CheckBox _startupPassEnabled = new() { Text = "Require password on startup", AutoSize = true };
    private readonly PasswordEntry _startupPass = new();
    private readonly NumericUpDown _idleGrace = new() { Minimum = 0, Maximum = 3600, Width = 180 };
    private readonly CheckBox _startWithWindows = new() { Text = "Start with Windows", AutoSize = true };
    private readonly CheckBox _accessLog = new() { Text = "Enable access log", AutoSize = true };
    private readonly DataGridView _portMaps = new()
    {
        Dock = DockStyle.Fill,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AllowUserToAddRows = true
    };

    public OptionsForm(ProxyHost host)
    {
        _host = host;
        UiTheme.ApplyForm(this);
        Text = "Options";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimizeBox = false;
        ClientSize = new Size(860, 520);
        UiLayout.KeepOnScreen(this, new Size(720, 420));

        _parentType.Items.AddRange(["None", "Http", "Socks5"]);
        _bandwidthDir.Items.AddRange(["Both", "Download", "Upload"]);
        foreach (var box in new TextBox[] { _bind, _parentHost, _parentUser, _smtpHost, _popHost, _cachePath })
        {
            UiTheme.StyleTextBox(box);
        }
        UiTheme.StyleGrid(_portMaps);
        _portMaps.AllowUserToAddRows = true;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 64,
            BackColor = UiTheme.Surface
        };
        UiTheme.AttachHeaderChrome(header);
        header.Controls.Add(new Label
        {
            Text = "Options",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(20, 12)
        });
        header.Controls.Add(new Label
        {
            Text = "Network listeners, cache, parent proxy, port maps, and security.",
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextSecondary,
            AutoSize = true,
            Location = new Point(20, 36)
        });

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = UiTheme.BodyFont, Padding = new Point(16, 6) };
        tabs.TabPages.Add(BuildGeneralTab());
        tabs.TabPages.Add(BuildNetworkTab());
        tabs.TabPages.Add(BuildPortMapTab());
        tabs.TabPages.Add(BuildSecurityTab());

        var buttons = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            BackColor = UiTheme.Surface,
            Padding = new Padding(16, 12, 16, 12)
        };
        buttons.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, buttons.Width, 0);
        };
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        var cancel = new Button { Text = "Cancel", Width = 100, Height = 36, DialogResult = DialogResult.Cancel, Margin = new Padding(0, 0, 8, 0) };
        var ok = new Button { Text = "Save", Width = 100, Height = 36, Margin = new Padding(0) };
        UiTheme.StyleSecondaryButton(cancel);
        UiTheme.StylePrimaryButton(ok);
        ok.Click += (_, _) => Save();
        flow.Controls.Add(cancel);
        flow.Controls.Add(ok);
        buttons.Controls.Add(flow);
        buttons.Resize += (_, _) =>
        {
            var wanted = flow.Height + 24;
            if (wanted > 64 && buttons.Height != wanted)
            {
                buttons.Height = wanted;
            }

            flow.Left = Math.Max(8, buttons.ClientSize.Width - flow.Width - 16);
            flow.Top = Math.Max(8, (buttons.ClientSize.Height - flow.Height) / 2);
        };
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(tabs);
        Controls.Add(buttons);
        Controls.Add(header);
        LoadValues();
    }

    private TabPage BuildGeneralTab()
    {
        var page = new TabPage("General") { BackColor = UiTheme.AppBg, Padding = new Padding(12) };
        var panel = CreateGrid(out var host);
        var row = 0;
        UiLayout.AddPair(panel, ref row, "Bind address", _bind, "", _socks4);
        UiLayout.AddPair(panel, ref row, "Idle grace (sec)", _idleGrace, "Bandwidth", _bandwidthDir);
        UiLayout.AddPair(panel, ref row, "", _accessLog, "", _startWithWindows);
        UiLayout.AddPair(panel, ref row, "", _cacheEnabled, "Cache max (MB)", _cacheMb);
        UiLayout.AddSpan(panel, ref row, "Cache path", _cachePath);
        UiLayout.AddPair(panel, ref row, "Cache TTL (min)", _cacheTtl, "", Blank());
        page.Controls.Add(host);
        return page;
    }

    private TabPage BuildNetworkTab()
    {
        var page = new TabPage("Network / Mail / Parent") { BackColor = UiTheme.AppBg, Padding = new Padding(12) };
        var panel = CreateGrid(out var host);
        var row = 0;
        UiLayout.AddPair(panel, ref row, "Parent proxy", _parentType, "Parent host", _parentHost);
        UiLayout.AddPair(panel, ref row, "Parent port", _parentPort, "Parent user", _parentUser);
        UiLayout.AddPair(panel, ref row, "Parent password", _parentPass, "", Blank());
        UiLayout.AddPair(panel, ref row, "Default SMTP host", _smtpHost, "Default SMTP port", _smtpPort);
        UiLayout.AddPair(panel, ref row, "Default POP3 host", _popHost, "Default POP3 port", _popPort);
        page.Controls.Add(host);
        return page;
    }

    private TabPage BuildPortMapTab()
    {
        var page = new TabPage("Port Map") { BackColor = UiTheme.AppBg, Padding = new Padding(12) };
        _portMaps.Columns.Add("Enabled", "Enabled");
        _portMaps.Columns.Add("Name", "Name");
        _portMaps.Columns.Add("BindAddress", "Bind");
        _portMaps.Columns.Add("LocalPort", "Local Port");
        _portMaps.Columns.Add("RemoteHost", "Remote Host");
        _portMaps.Columns.Add("RemotePort", "Remote Port");
        var card = UiTheme.CreateCard(accentBar: false);
        card.Dock = DockStyle.Fill;
        card.Padding = new Padding(1);
        _portMaps.Dock = DockStyle.Fill;
        card.Controls.Add(_portMaps);
        page.Controls.Add(card);
        page.Controls.Add(new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Text = "Map a local TCP port to a remote host:port (Telnet, NNTP, SSL mail, etc.).",
            ForeColor = UiTheme.TextSecondary,
            Font = UiTheme.SmallFont,
            Padding = new Padding(4, 8, 4, 0)
        });
        return page;
    }

    private TabPage BuildSecurityTab()
    {
        var page = new TabPage("Security / Admin") { BackColor = UiTheme.AppBg, Padding = new Padding(12) };
        var panel = CreateGrid(out var host);
        var row = 0;
        UiLayout.AddPair(panel, ref row, "", _remoteAdmin, "Admin port", _adminPort);
        UiLayout.AddPair(panel, ref row, "Admin password", _adminPass, "", Blank());
        UiLayout.AddPair(panel, ref row, "", _protectAccounts, "Accounts password", _accountsPass);
        UiLayout.AddPair(panel, ref row, "", _startupPassEnabled, "Startup password", _startupPass);
        page.Controls.Add(host);
        return page;
    }

    private static Label Blank() => new() { AutoSize = true, Text = string.Empty };

    private static TableLayoutPanel CreateGrid(out Panel host)
    {
        var panel = UiLayout.TwoColumnGrid(UiTheme.Surface, 148);
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        host = UiLayout.HostFieldGrid(panel);
        host.Padding = new Padding(1);
        return panel;
    }

    private void LoadValues()
    {
        var s = _host.Settings;
        _bind.Text = s.Http.BindAddress;
        _socks4.Checked = s.EnableSocks4;
        UiLayout.SelectOrFirst(_parentType, s.ParentProxyType.ToString());
        _parentHost.Text = s.ParentProxyHost;
        _parentPort.Value = Math.Max(1, s.ParentProxyPort);
        _parentUser.Text = s.ParentProxyUser;
        _parentPass.Value = PasswordProtector.Unprotect(s.ParentProxyPasswordProtected);
        _smtpHost.Text = s.DefaultSmtpHost;
        _smtpPort.Value = Math.Max(1, s.DefaultSmtpPort);
        _popHost.Text = s.DefaultPop3Host;
        _popPort.Value = Math.Max(1, s.DefaultPop3Port);
        _cacheEnabled.Checked = s.CacheEnabled;
        _cachePath.Text = s.CachePath;
        _cacheMb.Value = Math.Max(1, s.CacheMaxBytes / (1024 * 1024));
        _cacheTtl.Value = Math.Max(1, s.CacheTtlMinutes);
        UiLayout.SelectOrFirst(_bandwidthDir, s.BandwidthDirection.ToString());
        _remoteAdmin.Checked = s.RemoteAdminEnabled;
        _adminPort.Value = Math.Max(1, s.AdminPort);
        _adminPass.Value = PasswordProtector.Unprotect(s.AdminPasswordProtected);
        _protectAccounts.Checked = s.ProtectAccountManager;
        _accountsPass.Value = PasswordProtector.Unprotect(s.AccountManagerPasswordProtected);
        _startupPassEnabled.Checked = s.RequirePasswordOnStartup;
        _startupPass.Value = PasswordProtector.Unprotect(s.StartupPasswordProtected);
        _idleGrace.Value = s.IdleGraceSeconds;
        _startWithWindows.Checked = s.StartWithWindows;
        _accessLog.Checked = s.AccessLogEnabled;

        foreach (var rule in s.PortMaps)
        {
            _portMaps.Rows.Add(rule.Enabled, rule.Name, rule.BindAddress, rule.LocalPort, rule.RemoteHost, rule.RemotePort);
        }
    }

    private void Save()
    {
        var s = _host.Settings;
        var bind = string.IsNullOrWhiteSpace(_bind.Text) ? "0.0.0.0" : _bind.Text.Trim();
        s.Http.BindAddress = bind;
        s.Socks.BindAddress = bind;
        s.Ftp.BindAddress = bind;
        s.Smtp.BindAddress = bind;
        s.Pop3.BindAddress = bind;
        s.EnableSocks4 = _socks4.Checked;
        s.ParentProxyType = Enum.Parse<ParentProxyType>(_parentType.SelectedItem?.ToString() ?? "None");
        s.ParentProxyHost = _parentHost.Text.Trim();
        s.ParentProxyPort = (int)_parentPort.Value;
        s.ParentProxyUser = _parentUser.Text.Trim();
        s.ParentProxyPasswordProtected = PasswordProtector.Protect(_parentPass.Value);
        s.DefaultSmtpHost = _smtpHost.Text.Trim();
        s.DefaultSmtpPort = (int)_smtpPort.Value;
        s.DefaultPop3Host = _popHost.Text.Trim();
        s.DefaultPop3Port = (int)_popPort.Value;
        s.CacheEnabled = _cacheEnabled.Checked;
        s.CachePath = string.IsNullOrWhiteSpace(_cachePath.Text) ? AppPaths.DefaultCachePath : _cachePath.Text.Trim();
        s.CacheMaxBytes = (long)_cacheMb.Value * 1024L * 1024L;
        s.CacheTtlMinutes = (int)_cacheTtl.Value;
        s.BandwidthDirection = Enum.Parse<BandwidthDirection>(_bandwidthDir.SelectedItem?.ToString() ?? "Both");
        s.RemoteAdminEnabled = _remoteAdmin.Checked;
        s.AdminPort = (int)_adminPort.Value;
        s.AdminPasswordProtected = PasswordProtector.Protect(_adminPass.Value);
        s.ProtectAccountManager = _protectAccounts.Checked;
        s.AccountManagerPasswordProtected = PasswordProtector.Protect(_accountsPass.Value);
        s.RequirePasswordOnStartup = _startupPassEnabled.Checked;
        s.StartupPasswordProtected = PasswordProtector.Protect(_startupPass.Value);
        s.IdleGraceSeconds = (int)_idleGrace.Value;
        s.StartWithWindows = _startWithWindows.Checked;
        s.AccessLogEnabled = _accessLog.Checked;

        s.PortMaps.Clear();
        foreach (DataGridViewRow row in _portMaps.Rows)
        {
            if (row.IsNewRow)
            {
                continue;
            }

            var name = row.Cells[1].Value?.ToString() ?? string.Empty;
            var remoteHost = row.Cells[4].Value?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(remoteHost))
            {
                continue;
            }

            s.PortMaps.Add(new PortMapRule
            {
                Enabled = row.Cells[0].Value is true or "True" or "true" or 1 or "1",
                Name = name,
                BindAddress = row.Cells[2].Value?.ToString() ?? "0.0.0.0",
                LocalPort = int.TryParse(row.Cells[3].Value?.ToString(), out var lp) ? lp : 0,
                RemoteHost = remoteHost,
                RemotePort = int.TryParse(row.Cells[5].Value?.ToString(), out var rp) ? rp : 0
            });
        }

        _host.SaveSettings(s);
        DialogResult = DialogResult.OK;
    }
}
