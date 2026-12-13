using Microsoft.Win32;
using ProxyOne.App.Ui;
using ProxyOne.Core.Proxy;
using ProxyOne.Core.Storage;

namespace ProxyOne.App.Forms;

public sealed class MainForm : Form, MainFormMarker
{
    private readonly ProxyHost _host;
    private readonly ServiceRow _http = new("HTTP / HTTPS", "Web & CONNECT");
    private readonly ServiceRow _socks = new("SOCKS 4/5", "Apps & tunnels");
    private readonly ServiceRow _ftp = new("FTP", "File transfer");
    private readonly ServiceRow _smtp = new("SMTP", "Outbound mail");
    private readonly ServiceRow _pop3 = new("POP3", "Inbound mail");
    private readonly StatusBadge _badge = new();
    private readonly MetricCard _onlineCard = new("Online users");
    private readonly MetricCard _connectionsCard = new("Connections");
    private readonly MetricCard _trafficCard = new("Total traffic");
    private readonly Button _startStop = new() { Text = "Start Proxy", Width = 180, Height = 40 };
    private readonly Label _footerHint = new();
    private readonly NotifyIcon _tray;
    private readonly Icon _appIcon;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    public MainForm(ProxyHost host)
    {
        _host = host;
        _appIcon = AppIconFactory.Create();
        UiTheme.ApplyForm(this);
        Text = "ProxyOne";
        Icon = _appIcon;
        ClientSize = new Size(980, 760);
        UiLayout.KeepOnScreen(this, new Size(760, 520));

        var header = BuildHeader();
        var body = BuildBody();
        var footer = BuildFooter();

        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);

        _tray = new NotifyIcon
        {
            Text = "ProxyOne",
            Visible = true,
            Icon = _appIcon
        };
        _tray.DoubleClick += (_, _) => RestoreFromTray();
        var trayMenu = new ContextMenuStrip { Font = UiTheme.BodyFont };
        trayMenu.Items.Add("Open ProxyOne", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add("Start / Stop", null, (_, _) => Toggle());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Exit", null, (_, _) => Close());
        _tray.ContextMenuStrip = trayMenu;

        LoadSettingsToUi();
        UpdateStatus();
        _timer.Tick += (_, _) => UpdateStatus();
        _timer.Start();
        FormClosing += OnFormClosing;
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                HideToTray();
            }
        };
    }

    private Panel BuildHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 78,
            BackColor = UiTheme.HeaderBg,
            Padding = new Padding(24, 0, 24, 0)
        };

        var brand = new Label
        {
            Text = "ProxyOne",
            AutoSize = true,
            Font = UiTheme.TitleFont,
            ForeColor = UiTheme.HeaderText,
            Location = new Point(24, 16)
        };
        var subtitle = new Label
        {
            Text = "Windows proxy server  ·  account control  ·  live monitoring",
            AutoSize = true,
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.HeaderMuted,
            Location = new Point(26, 46)
        };
        _badge.Location = new Point(Width - 160, 25);
        _badge.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        header.Controls.Add(brand);
        header.Controls.Add(subtitle);
        header.Controls.Add(_badge);
        header.Paint += (_, e) =>
        {
            using var accent = new SolidBrush(UiTheme.Accent);
            e.Graphics.FillRectangle(accent, 0, header.Height - 3, header.Width, 3);
        };
        header.Resize += (_, _) => _badge.Left = header.Width - _badge.Width - 24;
        return header;
    }

    private Panel BuildBody()
    {
        var body = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(24),
            BackColor = UiTheme.AppBg
        };

        var metrics = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 88,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(0),
            Margin = new Padding(0),
            BackColor = UiTheme.AppBg
        };
        var metricCards = new[] { _onlineCard, _connectionsCard, _trafficCard };
        for (var i = 0; i < metricCards.Length; i++)
        {
            metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / metricCards.Length));
            var card = metricCards[i];
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(i == 0 ? 0 : 8, 0, i == metricCards.Length - 1 ? 0 : 8, 0);
            metrics.Controls.Add(card, i, 0);
        }

        var gap = new Panel { Dock = DockStyle.Top, Height = 16, BackColor = UiTheme.AppBg };

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(0),
            BackColor = UiTheme.AppBg
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var servicesCard = UiTheme.CreateCard(accentBar: false);
        servicesCard.Dock = DockStyle.Fill;
        servicesCard.Margin = new Padding(0, 0, 8, 0);
        var servicesTitle = new Label
        {
            Text = "Proxy Services",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(18, 16)
        };
        var servicesHint = new Label
        {
            Text = "Enable listeners and assign ports before starting.",
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextSecondary,
            AutoSize = true,
            Location = new Point(18, 40)
        };
        var rows = new FlowLayoutPanel
        {
            Location = new Point(18, 70),
            Width = 520,
            Height = 260,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        foreach (var row in new[] { _http, _socks, _ftp, _smtp, _pop3 })
        {
            row.Width = Math.Max(360, rows.Width - 8);
            rows.Controls.Add(row);
        }

        servicesCard.Controls.Add(servicesTitle);
        servicesCard.Controls.Add(servicesHint);
        servicesCard.Controls.Add(rows);
        servicesCard.Resize += (_, _) =>
        {
            rows.Width = Math.Max(200, servicesCard.ClientSize.Width - rows.Left - 16);
            rows.Height = Math.Max(80, servicesCard.ClientSize.Height - rows.Top - 16);
            foreach (Control row in rows.Controls)
            {
                row.Width = Math.Max(200, rows.ClientSize.Width - 2);
            }
        };

        var actionsCard = UiTheme.CreateCard(accentBar: false);
        actionsCard.Dock = DockStyle.Fill;
        actionsCard.Margin = new Padding(8, 0, 0, 0);
        var actionsTitle = new Label
        {
            Text = "Operations",
            Font = UiTheme.SectionFont,
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(18, 16)
        };
        var actionsHint = new Label
        {
            Text = "Run the proxy and open management tools.",
            Font = UiTheme.SmallFont,
            ForeColor = UiTheme.TextSecondary,
            AutoSize = true,
            Location = new Point(18, 40)
        };
        var stack = new FlowLayoutPanel
        {
            Location = new Point(18, 70),
            Width = 220,
            Height = 320,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(0),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };

        UiTheme.StylePrimaryButton(_startStop);
        _startStop.Height = 44;
        _startStop.Margin = new Padding(0, 0, 0, 14);
        _startStop.Click += (_, _) => Toggle();

        stack.Controls.Add(_startStop);
        stack.Controls.Add(MakeAction("Accounts", "Users, limits, filters", OpenAccounts));
        stack.Controls.Add(MakeAction("Options", "Ports, cache, admin", OpenOptions));
        stack.Controls.Add(MakeAction("Monitor", "Live sessions", OpenMonitor));
        stack.Controls.Add(MakeAction("Site Report", "Sites & traffic per user", OpenSiteReport));
        stack.Controls.Add(MakeAction("Open Log", "Access history", OpenLog));
        stack.Controls.Add(MakeAction("Hide to Tray", "Keep running in background", (_, _) => HideToTray()));

        actionsCard.Controls.Add(actionsTitle);
        actionsCard.Controls.Add(actionsHint);
        actionsCard.Controls.Add(stack);
        actionsCard.Resize += (_, _) =>
        {
            stack.Width = Math.Max(140, actionsCard.ClientSize.Width - stack.Left - 18);
            stack.Height = Math.Max(80, actionsCard.ClientSize.Height - stack.Top - 16);
            var scrollbar = stack.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0;
            foreach (Control c in stack.Controls)
            {
                c.Width = Math.Max(120, stack.ClientSize.Width - scrollbar);
            }
        };

        content.Controls.Add(servicesCard, 0, 0);
        content.Controls.Add(actionsCard, 1, 0);

        body.Controls.Add(content);
        body.Controls.Add(gap);
        body.Controls.Add(metrics);
        return body;
    }

    private Panel BuildFooter()
    {
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            BackColor = UiTheme.Surface,
            Padding = new Padding(24, 0, 24, 0)
        };
        footer.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.Border);
            e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };
        _footerHint.AutoSize = true;
        _footerHint.Font = UiTheme.SmallFont;
        _footerHint.ForeColor = UiTheme.TextMuted;
        _footerHint.Location = new Point(24, 12);
        _footerHint.Text = "Data folder: " + AppPaths.Root;
        footer.Controls.Add(_footerHint);
        return footer;
    }

    private static Control MakeAction(string title, string subtitle, EventHandler onClick)
    {
        var tile = new ActionTile(title, subtitle)
        {
            Width = 200,
            Margin = new Padding(0, 0, 0, 8)
        };
        tile.Click += onClick;
        return tile;
    }

    private void LoadSettingsToUi()
    {
        var s = _host.Settings;
        _http.Enable.Checked = s.Http.Enabled;
        _socks.Enable.Checked = s.Socks.Enabled;
        _ftp.Enable.Checked = s.Ftp.Enabled;
        _smtp.Enable.Checked = s.Smtp.Enabled;
        _pop3.Enable.Checked = s.Pop3.Enabled;
        _http.Port.Value = s.Http.Port;
        _socks.Port.Value = s.Socks.Port;
        _ftp.Port.Value = s.Ftp.Port;
        _smtp.Port.Value = s.Smtp.Port;
        _pop3.Port.Value = s.Pop3.Port;
    }

    private void ApplyUiToSettings()
    {
        var s = _host.Settings;
        s.Http.Enabled = _http.Enable.Checked;
        s.Socks.Enabled = _socks.Enable.Checked;
        s.Ftp.Enabled = _ftp.Enable.Checked;
        s.Smtp.Enabled = _smtp.Enable.Checked;
        s.Pop3.Enabled = _pop3.Enable.Checked;
        s.Http.Port = (int)_http.Port.Value;
        s.Socks.Port = (int)_socks.Port.Value;
        s.Ftp.Port = (int)_ftp.Port.Value;
        s.Smtp.Port = (int)_smtp.Port.Value;
        s.Pop3.Port = (int)_pop3.Port.Value;
        _host.SettingsStore.Save(s);
    }

    private void Toggle()
    {
        try
        {
            if (_host.IsRunning)
            {
                _host.Stop();
            }
            else
            {
                ApplyUiToSettings();
                _host.ReloadSettings();
                if (!_host.IsRunning)
                {
                    _host.Start();
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        UpdateStatus();
    }

    private void UpdateStatus()
    {
        _host.Sessions.Sweep();
        var running = _host.IsRunning;
        _badge.SetRunning(running);
        _startStop.Text = running ? "Stop Proxy" : "Start Proxy";
        UiTheme.StylePrimaryButton(_startStop, danger: running);

        var online = _host.Sessions.Snapshot.Count;
        var connections = _host.Connections.Count;
        var traffic = _host.Store.GetAccounts().Sum(a => a.BytesUploaded + a.BytesDownloaded);
        _onlineCard.SetValue(online.ToString());
        _connectionsCard.SetValue(connections.ToString());
        _trafficCard.SetValue(FormatBytes(traffic));
        SetServiceInputsEnabled(!running);
    }

    private void SetServiceInputsEnabled(bool enabled)
    {
        foreach (var row in new[] { _http, _socks, _ftp, _smtp, _pop3 })
        {
            row.Enable.Enabled = enabled;
            row.Port.Enabled = enabled;
        }
    }

    private bool ConfirmAccountManagerPassword(string title)
    {
        var settings = _host.Settings;
        if (!settings.ProtectAccountManager)
        {
            return true;
        }

        var expected = PasswordProtector.Unprotect(settings.AccountManagerPasswordProtected);
        using var dlg = new PasswordPromptForm(title, "Enter account manager password:");
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Password == expected)
        {
            return true;
        }

        MessageBox.Show(this, "Invalid password.", "ProxyOne", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return false;
    }

    private void OpenAccounts(object? sender, EventArgs e)
    {
        if (!ConfirmAccountManagerPassword("Accounts"))
        {
            return;
        }

        using var form = new AccountsForm(_host);
        form.ShowDialog(this);
        UpdateStatus();
    }

    private void OpenSiteReport(object? sender, EventArgs e)
    {
        if (!ConfirmAccountManagerPassword("Site Report"))
        {
            return;
        }

        using var form = new SiteReportForm(_host);
        form.ShowDialog(this);
    }

    private void OpenOptions(object? sender, EventArgs e)
    {
        using var form = new OptionsForm(_host);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            LoadSettingsToUi();
            ApplyStartupWithWindows(_host.Settings.StartWithWindows);
            UpdateStatus();
        }
    }

    private void OpenMonitor(object? sender, EventArgs e)
    {
        using var form = new MonitorForm(_host);
        form.ShowDialog(this);
    }

    private void OpenLog(object? sender, EventArgs e)
    {
        var path = AppPaths.AccessLogPath;
        if (!File.Exists(path))
        {
            File.WriteAllText(path, string.Empty);
        }

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
        _tray.ShowBalloonTip(1500, "ProxyOne", "Still running in the system tray.", ToolTipIcon.Info);
    }

    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            var result = MessageBox.Show(this, "Exit ProxyOne and stop all proxy services?", "ProxyOne",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        _timer.Stop();
        _host.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        _appIcon.Dispose();
    }

    private static void ApplyStartupWithWindows(bool enabled)
    {
        const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, true) ?? Registry.CurrentUser.CreateSubKey(keyPath);
        if (enabled)
        {
            key.SetValue("ProxyOne", $"\"{Application.ExecutablePath}\"");
        }
        else if (key.GetValue("ProxyOne") is not null)
        {
            key.DeleteValue("ProxyOne", false);
        }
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

        return $"{size:0.##} {units[unit]}";
    }
}
